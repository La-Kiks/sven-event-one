import { Component, EventEmitter, Input, OnChanges, Output, SimpleChanges } from '@angular/core';
import { CommonModule } from '@angular/common';
import { TeamService } from '../../../services/team.service';
import { TeamDto as Team } from '../../../models/team-dto';
import { administrationLabel, categoryLabel } from '../team-labels';

// Slide-in panel showing one team, with its admin actions: payment toggle,
// deletion and activation email, each behind its own confirm/feedback state.
// The page loads the team and owns open/closed; this panel calls the API for
// its actions and reports each success so the page can update its data.
@Component({
  selector: 'app-team-detail-panel',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './team-detail-panel.component.html',
  styleUrls: ['./team-detail-panel.component.scss']
})
export class TeamDetailPanelComponent implements OnChanges {
  @Input({ required: true }) open = false;
  @Input() team: Team | null = null;
  @Input() loading = false;
  @Input() error = '';

  @Output() closed = new EventEmitter<void>();
  @Output() deleted = new EventEmitter<number>();
  @Output() paymentChanged = new EventEmitter<{ teamId: number; isPaid: boolean }>();
  @Output() accountCreated = new EventEmitter<number>();

  // Delete state
  showDeleteConfirm = false;
  isDeleting = false;
  deleteError = '';

  // Payment toggle state
  pendingPaymentConfirm = false;
  isTogglingPayment = false;
  paymentError = '';

  // Account creation state
  isCreatingAccount = false;
  createAccountMessage = '';
  createAccountError = '';

  readonly getAdminLabel = administrationLabel;
  readonly getCategoryLabel = categoryLabel;

  constructor(private teamService: TeamService) { }

  ngOnChanges(changes: SimpleChanges): void {
    // A new team starts loading: start from a clean slate.
    if (changes['loading'] && this.loading) {
      this.resetConfirms();
      this.createAccountMessage = '';
      this.createAccountError = '';
    }
    // Panel closed: drop any pending confirmation.
    if (changes['open'] && !this.open) {
      this.resetConfirms();
    }
  }

  private resetConfirms(): void {
    this.showDeleteConfirm = false;
    this.deleteError = '';
    this.pendingPaymentConfirm = false;
    this.paymentError = '';
  }

  getOutfitTagLabel(value: string): string | null {
    const labels: Record<string, string> = {
      yes: 'Tenue : oui',
      lend: 'Tenue : à prêter',
    };
    return labels[value] ?? null;
  }

  close(): void {
    this.closed.emit();
  }

  confirmDelete(): void {
    this.showDeleteConfirm = true;
    this.deleteError = '';
  }

  cancelDelete(): void {
    this.showDeleteConfirm = false;
    this.deleteError = '';
  }

  deleteTeam(): void {
    if (!this.team) return;
    const teamId = this.team.id;
    this.isDeleting = true;
    this.deleteError = '';

    this.teamService.deleteTeam(teamId).subscribe({
      next: () => {
        this.deleted.emit(teamId);
        this.isDeleting = false;
      },
      error: () => {
        this.deleteError = 'Échec de la suppression de l\'équipe. Réessayez.';
        this.isDeleting = false;
      }
    });
  }

  requestPaymentToggle(): void {
    this.pendingPaymentConfirm = true;
    this.paymentError = '';
  }

  cancelPaymentToggle(): void {
    this.pendingPaymentConfirm = false;
    this.paymentError = '';
  }

  togglePayment(team: Team): void {
    if (this.isTogglingPayment) return;

    this.isTogglingPayment = true;
    this.paymentError = '';
    const newValue = !team.isPaid;

    this.teamService.setPaymentStatus(team.id, newValue).subscribe({
      next: () => {
        this.paymentChanged.emit({ teamId: team.id, isPaid: newValue });
        this.isTogglingPayment = false;
        this.pendingPaymentConfirm = false;
      },
      error: () => {
        this.isTogglingPayment = false;
        this.paymentError = "Échec de la mise à jour du statut de paiement. Réessayez.";
      }
    });
  }

  createAccount(team: Team): void {
    this.isCreatingAccount = true;
    this.createAccountMessage = '';
    this.createAccountError = '';

    this.teamService.createAccount(team.id).subscribe({
      next: () => {
        this.isCreatingAccount = false;
        this.createAccountMessage = "Email d'activation envoyé.";
        this.accountCreated.emit(team.id);
      },
      error: (err) => {
        this.isCreatingAccount = false;
        this.createAccountError = err.status === 409
          ? 'Ce compte est déjà activé.'
          : "Échec de l'envoi de l'email d'activation.";
      }
    });
  }
}
