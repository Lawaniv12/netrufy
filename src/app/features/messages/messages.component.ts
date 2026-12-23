import { CommonModule } from '@angular/common';
import { Component, inject, OnDestroy, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { IconComponent } from '../../shared/icon/icon.component';
import { ApiService } from '../../core/services/api.service';
import { AuthService } from '../../core/services/auth.service';
import { RealtimeService } from '../../core/services/realtime.service';
import { DashboardShellComponent } from '../../shared/dashboard-shell/dashboard-shell.component';
import { DirectConversation, DirectMessage, DirectMessageReport } from '../../core/models/models';

@Component({
  selector: 'app-messages',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink, DashboardShellComponent, IconComponent],
  templateUrl: './messages.component.html',
  styleUrl: './messages.component.scss',
})
export class MessagesComponent implements OnDestroy {
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);
  private readonly realtime = inject(RealtimeService);
  private readonly route = inject(ActivatedRoute);
  private readonly unsubscribers: Array<() => void> = [];
  private handledRequestedConversation = false;

  readonly conversations = signal<DirectConversation[]>([]);
  readonly messages = signal<DirectMessage[]>([]);
  readonly hasOlderMessages = signal(false);
  readonly selectedId = signal<string | null>(null);
  readonly draft = signal('');
  readonly reportReason = signal<DirectMessageReport['reason']>('spam');
  readonly reportDetails = signal('');
  readonly loading = signal(true);
  readonly loadingMessages = signal(false);
  readonly sending = signal(false);
  readonly error = signal<string | null>(null);
  readonly status = signal<string | null>(null);
  readonly reportOpen = signal(false);

  constructor() {
    void this.loadInbox();
    this.unsubscribers.push(
      this.realtime.on('conversations_changed', () => void this.loadInbox()),
      this.realtime.on('message_created', ({ conversation_id }) => {
        if (conversation_id === this.selectedId()) void this.loadMessages();
        else void this.loadInbox();
      }),
      this.realtime.on('reconnected', () => {
        void this.loadInbox();
        if (this.selectedId()) void this.loadMessages();
      }),
    );
  }

  ngOnDestroy() {
    for (const unsubscribe of this.unsubscribers) unsubscribe();
  }

  get incomingRequests() {
    const profileId = this.auth.profile()?.id;
    return this.conversations().filter((item) => item.status === 'pending' && item.recipient_id === profileId);
  }

  get outgoingRequests() {
    const profileId = this.auth.profile()?.id;
    return this.conversations().filter((item) => item.status === 'pending' && item.requester_id === profileId);
  }

  get unreadTotal() {
    return this.conversations().reduce((total, item) => total + (item.unread_count ?? 0), 0);
  }

  tone(id: string) {
    let hash = 0;
    for (const char of id ?? '') hash = (hash * 31 + char.charCodeAt(0)) | 0;
    return Math.abs(hash) % 4;
  }

  get acceptedConversations() {
    return this.conversations().filter((item) => item.status === 'accepted');
  }

  get selectedConversation() {
    return this.conversations().find((item) => item.id === this.selectedId()) ?? null;
  }

  get currentProfileId() {
    return this.auth.profile()?.id ?? '';
  }

  async loadInbox() {
    this.error.set(null);
    const { data, error } = await this.api.get<DirectConversation[]>('/api/messages/conversations');
    this.loading.set(false);
    if (error) {
      this.error.set(error.message);
      return;
    }
    this.conversations.set(data ?? []);
    const requestedId = this.route.snapshot.queryParamMap.get('conversation');
    if (!this.handledRequestedConversation && requestedId) {
      this.handledRequestedConversation = true;
      const requested = this.conversations().find((item) => item.id === requestedId);
      if (requested) void this.openConversation(requested);
    }
    if (this.selectedId() && !this.conversations().some((item) => item.id === this.selectedId())) {
      this.selectedId.set(null);
      this.messages.set([]);
    }
  }

  async openConversation(conversation: DirectConversation) {
    this.selectedId.set(conversation.id);
    this.status.set(null);
    this.error.set(null);
    this.draft.set('');
    this.reportOpen.set(false);
    this.messages.set([]);
    this.hasOlderMessages.set(false);
    if (conversation.status !== 'accepted' || conversation.blocked_by_me || conversation.blocked_by_them) return;
    await this.loadMessages();
  }

  async loadMessages() {
    const conversation = this.selectedConversation;
    if (!conversation || conversation.status !== 'accepted') return;
    this.loadingMessages.set(true);
    const { data, error } = await this.api.get<DirectMessage[]>(`/api/messages/conversations/${conversation.id}/messages`, { limit: 51 });
    this.loadingMessages.set(false);
    if (error) {
      this.error.set(error.message);
      return;
    }
    if (this.selectedId() !== conversation.id) return;
    const rows = data ?? [];
    this.hasOlderMessages.set(rows.length > 50);
    this.messages.set(rows.slice(0, 50).reverse());
    await this.api.post(`/api/messages/conversations/${conversation.id}/read`);
    await this.loadInbox();
  }

  async loadOlderMessages() {
    const conversation = this.selectedConversation;
    const currentMessages = this.messages();
    if (!conversation || !currentMessages.length || !this.hasOlderMessages() || this.loadingMessages()) return;
    this.loadingMessages.set(true);
    const { data, error } = await this.api.get<DirectMessage[]>(`/api/messages/conversations/${conversation.id}/messages`, {
      before: currentMessages[0].created_at,
      limit: 51,
    });
    this.loadingMessages.set(false);
    if (error) {
      this.error.set(error.message);
      return;
    }
    if (this.selectedId() !== conversation.id) return;
    const rows = data ?? [];
    this.hasOlderMessages.set(rows.length > 50);
    this.messages.set([...rows.slice(0, 50).reverse(), ...this.messages()]);
  }

  backToInbox() {
    this.selectedId.set(null);
    this.messages.set([]);
  }

  async sendMessage() {
    const conversation = this.selectedConversation;
    const body = this.draft().trim();
    if (!conversation || conversation.status !== 'accepted' || !body || body.length > 2000 || this.sending()) return;
    this.error.set(null);
    this.sending.set(true);
    const { error } = await this.api.post(`/api/messages/conversations/${conversation.id}/messages`, { body });
    this.sending.set(false);
    if (error) {
      this.error.set(error.message);
      return;
    }
    this.draft.set('');
    await this.loadMessages();
  }

  async respondToRequest(conversation: DirectConversation, acceptRequest: boolean) {
    this.error.set(null);
    const { error } = await this.api.post(`/api/messages/conversations/${conversation.id}/respond`, { accept: acceptRequest });
    if (error) {
      this.error.set(error.message);
      return;
    }
    this.status.set(acceptRequest ? 'Request accepted. You can now chat.' : 'Request declined.');
    await this.loadInbox();
    if (acceptRequest) {
      const accepted = this.conversations().find((item) => item.id === conversation.id);
      if (accepted) await this.openConversation(accepted);
    } else if (this.selectedId() === conversation.id) {
      this.selectedId.set(null);
    }
  }

  async cancelRequest(conversation: DirectConversation) {
    this.error.set(null);
    const { error } = await this.api.post(`/api/messages/conversations/${conversation.id}/cancel`);
    if (error) {
      this.error.set(error.message);
      return;
    }
    this.status.set('Request cancelled.');
    this.selectedId.set(null);
    await this.loadInbox();
  }

  async toggleBlock(conversation: DirectConversation) {
    const shouldBlock = !conversation.blocked_by_me;
    this.error.set(null);
    const { error } = await this.api.post(`/api/messages/conversations/${conversation.id}/block`, { block: shouldBlock });
    if (error) {
      this.error.set(error.message);
      return;
    }
    this.status.set(shouldBlock ? 'Member blocked. Messages are disabled.' : 'Member unblocked.');
    await this.loadInbox();
  }

  async reportConversation(conversation: DirectConversation) {
    this.error.set(null);
    const { error } = await this.api.post(`/api/messages/conversations/${conversation.id}/report`, {
      reason: this.reportReason(),
      details: this.reportDetails().trim() || null,
    });
    if (error) {
      this.error.set(error.message);
      return;
    }
    this.reportOpen.set(false);
    this.reportDetails.set('');
    this.status.set('Report sent to the administrators.');
  }

  messageTime(value: string) {
    return new Date(value).toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' });
  }

  initials(name: string) {
    return name.split(/\s+/).filter(Boolean).slice(0, 2).map((part) => part[0]).join('').toUpperCase();
  }
}
