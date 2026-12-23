import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '../../../core/services/auth.service';

/**
 * Landing page for links in our emails:
 *   ?flow=confirm&uid=…&token=…[&next=…]  confirms a new account and signs it in
 *   ?flow=reset&uid=…&token=…             lets the person choose a new password
 */
@Component({
  selector: 'app-auth-callback',
  standalone: true,
  imports: [FormsModule, RouterLink],
  templateUrl: './auth-callback.component.html',
})
export class AuthCallbackComponent {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly params = new URLSearchParams(globalThis.location.search);
  private readonly userId = this.params.get('uid') ?? '';
  private readonly token = this.params.get('token') ?? '';
  private readonly next = this.params.get('next');

  readonly error = signal<string | null>(null);
  readonly recovery = this.params.get('flow') === 'reset';
  readonly newPassword = signal('');
  readonly confirmPassword = signal('');
  readonly busy = signal(false);
  readonly saved = signal(false);

  constructor() {
    if (!this.userId || !this.token) {
      this.error.set('This link is invalid or has expired. Request a new one and try again.');
      return;
    }
    if (!this.recovery) void this.confirmEmail();
  }

  private async confirmEmail() {
    const { error } = await this.auth.confirmEmail(this.userId, this.token);
    if (error) { this.error.set(error.message); return; }
    await this.continue();
  }

  async savePassword() {
    this.error.set(null);
    if (this.newPassword().length < 8) {
      this.error.set('Choose a password with at least 8 characters.');
      return;
    }
    if (this.newPassword() !== this.confirmPassword()) {
      this.error.set('The passwords do not match.');
      return;
    }
    this.busy.set(true);
    const { error } = await this.auth.resetPassword(this.userId, this.token, this.newPassword());
    this.busy.set(false);
    if (error) { this.error.set(error.message); return; }
    this.saved.set(true);
    await this.continue();
  }

  private async continue() {
    if (this.next?.startsWith('/invite/')) {
      await this.router.navigateByUrl(this.next);
      return;
    }
    if (!this.auth.profile()) {
      this.error.set('Your account is not linked to a member profile. Ask an administrator for an invitation.');
      return;
    }
    // A new church's confirmation link carries next=/setup; homeAfterSignIn also sends unfinished admins there.
    await this.router.navigateByUrl(this.auth.homeAfterSignIn(this.next));
  }
}
