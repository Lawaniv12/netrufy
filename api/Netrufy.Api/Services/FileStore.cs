using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Netrufy.Api.Auth;

namespace Netrufy.Api.Services;

public static class Buckets
{
    /// <summary>Applicant photos. Private: served only through short-lived signed links.</summary>
    public const string Applications = "applications";
    /// <summary>Member profile photos. Public.</summary>
    public const string MemberPhotos = "member-photos";
}

public class StorageSettings
{
    /// <summary>Folder for uploaded files. Relative paths resolve against the app's content root.</summary>
    public string RootPath { get; set; } = "App_Data/storage";
}

public interface IFileStore
{
    Task SaveAsync(string bucket, string path, byte[] content);
    Task<byte[]?> ReadAsync(string bucket, string path);
    Task DeleteAsync(string bucket, string path);
}

/// <summary>
/// Stores files on local disk. On Azure App Service point RootPath at a folder under /home (it persists);
/// for several servers, replace this class with a blob-storage implementation of <see cref="IFileStore"/>.
/// </summary>
public partial class LocalFileStore : IFileStore
{
    private readonly string root;

    public LocalFileStore(IOptions<StorageSettings> options, IWebHostEnvironment environment)
    {
        root = Path.GetFullPath(Path.Combine(environment.ContentRootPath, options.Value.RootPath));
        Directory.CreateDirectory(root);
    }

    public async Task SaveAsync(string bucket, string path, byte[] content)
    {
        var fullPath = Resolve(bucket, path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        await File.WriteAllBytesAsync(fullPath, content);
    }

    public async Task<byte[]?> ReadAsync(string bucket, string path)
    {
        var fullPath = Resolve(bucket, path);
        return File.Exists(fullPath) ? await File.ReadAllBytesAsync(fullPath) : null;
    }

    public Task DeleteAsync(string bucket, string path)
    {
        var fullPath = Resolve(bucket, path);
        if (File.Exists(fullPath)) File.Delete(fullPath);
        return Task.CompletedTask;
    }

    private string Resolve(string bucket, string path)
    {
        if (!IsSafePath(bucket) || !IsSafePath(path)) throw new ArgumentException("Invalid storage path.");
        var fullPath = Path.GetFullPath(Path.Combine(root, bucket, path));
        if (!fullPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Invalid storage path.");
        return fullPath;
    }

    public static bool IsSafePath(string path) => SafePath().IsMatch(path) && !path.Contains("..");

    [GeneratedRegex(@"^[A-Za-z0-9_\-]+(/[A-Za-z0-9_\-.]+)*$")]
    private static partial Regex SafePath();
}

public static class Images
{
    public const int MaxPhotoBytes = 102_400;

    /// <summary>Detects JPEG, PNG and WebP from the file's bytes, so the browser-supplied type is never trusted.</summary>
    public static string? DetectContentType(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF) return "image/jpeg";
        if (data.Length >= 8 && data[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return "image/png";
        if (data.Length >= 12 && data[..4].SequenceEqual("RIFF"u8) && data[8..12].SequenceEqual("WEBP"u8)) return "image/webp";
        return null;
    }

    /// <summary>Reads an uploaded photo, enforcing the 100 KB limit and the allowed image types.</summary>
    public static async Task<(byte[]? Bytes, string? Error)> ReadPhotoAsync(IFormFile? file)
    {
        if (file is null || file.Length == 0) return (null, "Add a profile photo.");
        if (file.Length > MaxPhotoBytes) return (null, "Photo must be JPEG, PNG or WebP and no larger than 100 KB.");
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer);
        var bytes = buffer.ToArray();
        return DetectContentType(bytes) is null
            ? (null, "Photo must be JPEG, PNG or WebP and no larger than 100 KB.")
            : (bytes, null);
    }
}

/// <summary>Builds public links for stored files, and short-lived signed links for private ones.</summary>
public class FileUrls(IOptions<AppSettings> app, IOptions<JwtSettings> jwt, IHttpContextAccessor http)
{
    public static string MemberPhotoPath(string path) => $"/api/files/{Buckets.MemberPhotos}/{path}";

    /// <summary>Turns a stored relative link such as /api/files/... into an absolute one. Absolute links pass through.</summary>
    public string? Absolute(string? url)
    {
        if (string.IsNullOrEmpty(url) || !url.StartsWith('/')) return url;
        return BaseUrl() + url;
    }

    public string SignedApplicationPhoto(Guid applicationId, TimeSpan lifetime)
    {
        var expires = DateTimeOffset.UtcNow.Add(lifetime).ToUnixTimeSeconds();
        return $"{BaseUrl()}/api/files/{Buckets.Applications}/{applicationId}?exp={expires}&sig={Sign(applicationId, expires)}";
    }

    public bool VerifyApplicationPhoto(Guid applicationId, long expires, string? signature) =>
        expires >= DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        && signature is not null
        && Tokens.SafeEqual(Sign(applicationId, expires), signature);

    private string Sign(Guid applicationId, long expires)
    {
        var key = Encoding.UTF8.GetBytes("file-links:" + jwt.Value.SigningKey);
        var hash = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{Buckets.Applications}/{applicationId}|{expires}"));
        return Convert.ToHexStringLower(hash);
    }

    private string BaseUrl()
    {
        if (!string.IsNullOrWhiteSpace(app.Value.ApiBaseUrl)) return app.Value.ApiBaseUrl.TrimEnd('/');
        var request = http.HttpContext?.Request;
        return request is null ? "" : $"{request.Scheme}://{request.Host}{request.PathBase}";
    }
}
