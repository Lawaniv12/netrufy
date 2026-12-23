export const environment = {
  production: true,
  appUrl: null as string | null,
  /**
   * Empty means "same site as the app": use this when the API also serves the Angular build (see api/README.md).
   * If the app and API live on different domains, put the API's address here, e.g. 'https://api.example.com',
   * and add the app's address to Cors:AllowedOrigins in the API settings.
   */
  apiUrl: '',
};
