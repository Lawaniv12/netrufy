import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { ApiService } from '../../core/services/api.service';

type Stage = 'loading' | 'invalid' | 'need-code' | 'code-sent' | 'done';

/**
 * Public, account-free page at /g/:token. It talks only to the /api/guarantor endpoints,
 * which check the link token and SMS code on the server and return only what this page needs.
 */
@Component({
  selector: 'app-guarantor',
  standalone: true,
  imports: [FormsModule],
  templateUrl: './guarantor.component.html',
})
export class GuarantorComponent {
  private readonly route = inject(ActivatedRoute);
  private readonly api = inject(ApiService);

  readonly token = this.route.snapshot.paramMap.get('token') ?? '';
  readonly stage = signal<Stage>('loading');
  readonly memberName = signal('');
  readonly guarantorName = signal('');
  readonly error = signal<string | null>(null);
  readonly busy = signal(false);

  readonly code = signal('');
  readonly relationship = signal('');
  readonly yearsKnown = signal<number | null>(null);
  readonly statement = signal('');

  constructor() {
    this.checkToken();
  }

  private async checkToken() {
    const { data, error } = await this.api.post<{ member_name: string; guarantor_name: string }>(
      '/api/guarantor/status', { token: this.token });
    if (error || !data) { this.stage.set('invalid'); return; }
    this.memberName.set(data.member_name);
    this.guarantorName.set(data.guarantor_name);
    this.stage.set('need-code');
  }

  async sendCode() {
    this.error.set(null);
    this.busy.set(true);
    const { error } = await this.api.post('/api/guarantor/send-otp', { token: this.token });
    this.busy.set(false);
    if (error) { this.error.set(this.friendly(error.message)); return; }
    this.stage.set('code-sent');
  }

  async submit() {
    this.error.set(null);
    if (!/^\d{6}$/.test(this.code())) { this.error.set('Enter the 6-digit code.'); return; }
    if (this.statement().trim().length < 20) { this.error.set('Statement must be at least 20 characters.'); return; }
    this.busy.set(true);
    const { error } = await this.api.post('/api/guarantor/submit', {
      token: this.token,
      code: this.code(),
      relationship: this.relationship().trim(),
      years_known: this.yearsKnown(),
      statement: this.statement().trim(),
    });
    this.busy.set(false);
    if (error) { this.error.set(this.friendly(error.message)); return; }
    this.stage.set('done');
  }

  private friendly(code: string) {
    if (code === 'wait') return 'A code was just sent. Wait a minute before asking for another.';
    if (code === 'limit') return 'Too many codes have been sent for this link.';
    return 'That didn\u2019t work — the code may be wrong, expired, or already used.';
  }
}
