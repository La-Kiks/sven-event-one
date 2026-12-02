import { Component } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { AnnouncementService } from '../../services/announcement.service';
import { AnnouncementSendResult } from '../../models/announcement-send-result';
import { RouterModule } from '@angular/router';
import { AuthService } from '../../services/auth/auth.service';

@Component({
  selector: 'app-announcement',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule],
  templateUrl: './announcement.component.html',
  styleUrl: './announcement.component.scss'
})
export class AnnouncementComponent {
  readonly maxSubjectLength = 200;
  readonly maxMessageLength = 10000;

  currentUser: { username: string; role: string } | null = null;

  subject = '';
  message = '';

  testEmail = '';
  isSendingTest = false;
  testSuccess = '';
  testError = '';

  isLoadingCount = false;
  recipientCount: number | null = null;
  showConfirm = false;
  isSending = false;
  sendError = '';
  result: AnnouncementSendResult | null = null;

  constructor(private announcementService: AnnouncementService, public authService: AuthService) {
    this.currentUser = this.authService.getCurrentUser();
  }

  get canSend(): boolean {
    return this.subject.trim().length > 0 && this.message.trim().length > 0;
  }

  sendTest(): void {
    if (!this.canSend || !this.testEmail.trim()) return;
    this.isSendingTest = true;
    this.testSuccess = '';
    this.testError = '';

    const toEmail = this.testEmail.trim();
    this.announcementService.sendTest(this.subject, this.message, toEmail).subscribe({
      next: () => {
        this.isSendingTest = false;
        this.testSuccess = `Test envoyé à ${toEmail}.`;
      },
      error: (err) => {
        this.isSendingTest = false;
        this.testError = err.error?.error
          ?? (err.status === 400
            ? 'Vérifiez l\'adresse email, l\'objet et le message.'
            : "L'email de test n'a pas pu être envoyé.");
      }
    });
  }

  openConfirm(): void {
    if (!this.canSend) return;
    this.isLoadingCount = true;
    this.sendError = '';
    this.result = null;

    this.announcementService.getRecipientCount().subscribe({
      next: (res) => {
        this.isLoadingCount = false;
        if (res.count === 0) {
          this.sendError = 'Aucun participant inscrit : rien à envoyer.';
          return;
        }
        this.recipientCount = res.count;
        this.showConfirm = true;
      },
      error: () => {
        this.isLoadingCount = false;
        this.sendError = 'Impossible de récupérer le nombre de destinataires. Réessayez.';
      }
    });
  }

  cancelConfirm(): void {
    this.showConfirm = false;
  }

  sendToAll(): void {
    this.isSending = true;
    this.sendError = '';

    this.announcementService.sendToAll(this.subject, this.message).subscribe({
      next: (res) => {
        this.isSending = false;
        this.showConfirm = false;
        this.result = res;
      },
      error: (err) => {
        this.isSending = false;
        this.showConfirm = false;
        // A 400 is a validation rejection: nothing was sent, so show its reason.
        this.sendError = err.status === 400 && err.error?.error
          ? err.error.error
          : "L'envoi a échoué. Vérifiez les logs avant de réessayer : une partie des emails a pu partir.";
      }
    });
  }
}
