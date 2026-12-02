import { Component, EventEmitter, Input, Output } from '@angular/core';
import { CommonModule } from '@angular/common';
import { TeamService } from '../../../services/team.service';
import { BULK_SEND_STATUS } from '../../../models/bulk-send-status';
import { BulkAccountResult } from '../../../models/bulk-account-result';

// Confirm + results boxes for sending activation emails to every pending team.
// The trigger button lives in the page title; it calls openConfirm() on this component.
@Component({
  selector: 'app-bulk-activation',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './bulk-activation.component.html',
  styleUrls: ['./bulk-activation.component.scss']
})
export class BulkActivationComponent {
  @Input({ required: true }) pendingCount = 0;
  /** Ids of the teams whose activation email was sent. */
  @Output() accountsSent = new EventEmitter<number[]>();

  isSendingBulk = false;
  showBulkConfirm = false;
  bulkResults: BulkAccountResult[] | null = null;
  bulkError = '';

  constructor(private teamService: TeamService) { }

  openConfirm(): void {
    this.showBulkConfirm = true;
    this.bulkResults = null;
    this.bulkError = '';
  }

  cancelBulkConfirm(): void {
    this.showBulkConfirm = false;
  }

  sendBulkActivationEmails(): void {
    this.isSendingBulk = true;
    this.bulkError = '';

    this.teamService.createAccountsBulk().subscribe({
      next: (results) => {
        this.isSendingBulk = false;
        this.showBulkConfirm = false;
        this.bulkResults = results;
        this.accountsSent.emit(
          results.filter(r => r.status === BULK_SEND_STATUS.sent).map(r => r.teamId)
        );
      },
      error: () => {
        this.isSendingBulk = false;
        this.bulkError = "Échec de l'envoi groupé. Réessayez.";
      }
    });
  }

  bulkResultsSentCount(): number {
    return this.bulkResults?.filter(r => r.status === BULK_SEND_STATUS.sent).length ?? 0;
  }

  bulkResultsFailedCount(): number {
    return this.failedResults().length;
  }

  failedResults(): BulkAccountResult[] {
    return this.bulkResults?.filter(r => r.status === BULK_SEND_STATUS.failed) ?? [];
  }
}
