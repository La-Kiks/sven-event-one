import { AfterViewInit, Component, ElementRef, OnDestroy, OnInit, ViewChild } from '@angular/core';
import { CommonModule } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { ActivatedRoute, Router, RouterModule } from '@angular/router';
import { AuthService } from '../../services/auth/auth.service';
import { environment } from '../../core/runtime-env';
import { CATEGORY_LABELS } from '../../models/category';
import { BULK_SEND_STATUS } from '../../models/bulk-send-status';

interface Player {
  id: number;
  firstName: string;
  lastName: string;
  email: string;
  phoneNumber: string;
  category: string;
  outfit: string;
  volunteer: boolean;
  acceptMails: boolean;
}

interface Team {
  id: number;
  name: string;
  version: string;
  administration: string;
  category: string; // ← added
  isPaid: boolean;
  hasAccount: boolean;
  accountVerified: boolean;
  players: Player[];
}

@Component({
  selector: 'app-teams',
  standalone: true,
  imports: [CommonModule, RouterModule],
  templateUrl: './teams.component.html',
  styleUrls: ['./teams.component.scss']
})
export class TeamsComponent implements OnInit, AfterViewInit, OnDestroy {
  @ViewChild('topBar') topBarRef?: ElementRef<HTMLElement>;
  private topBarResizeObserver?: ResizeObserver;

  sortField: 'name' | 'version' | 'administration' | 'category' = 'name'; // ← category added
  sortDir: 'asc' | 'desc' = 'asc';
  sortedTeams: Team[] = [];
  teams: Team[] = [];
  isLoading = true;
  error = '';
  currentUser: { username: string; role: string } | null = null;

  // Panel state
  selectedTeam: Team | null = null;
  isPanelOpen = false;
  isPanelLoading = false;
  panelError = '';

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

  // Bulk account creation state
  isSendingBulk = false;
  showBulkConfirm = false;
  bulkResults: { teamId: number; teamName: string; status: string; error?: string }[] | null = null;
  bulkError = '';

  constructor(
    private http: HttpClient,
    public authService: AuthService,
    private route: ActivatedRoute,
    private router: Router,
    private elementRef: ElementRef<HTMLElement>
  ) {
    this.currentUser = this.authService.getCurrentUser();
  }

  ngAfterViewInit(): void {
    // The slide-in panel/backdrop offset needs the top bar's *actual* rendered
    // height, not a static SCSS constant — on mobile the bar wraps to multiple
    // lines and a fixed offset would let the panel overlap or gap from it.
    if (!this.topBarRef) return;
    const topBarEl = this.topBarRef.nativeElement;
    const updateHeight = () => {
      const height = topBarEl.getBoundingClientRect().height;
      this.elementRef.nativeElement.style.setProperty('--top-bar-height', `${height}px`);
    };
    updateHeight();
    this.topBarResizeObserver = new ResizeObserver(updateHeight);
    this.topBarResizeObserver.observe(topBarEl);
  }

  ngOnDestroy(): void {
    this.topBarResizeObserver?.disconnect();
  }

  ngOnInit(): void {
    this.http.get<Team[]>(`${environment.apiUrl}/api/Teams/teams`).subscribe({
      next: (data) => {
        this.teams = data;
        this.applySort();
        this.isLoading = false;

        const deepLinkedTeamId = Number(this.route.snapshot.queryParamMap.get('teamId'));
        if (deepLinkedTeamId && this.teams.some(t => t.id === deepLinkedTeamId)) {
          this.openPanel(deepLinkedTeamId);
          this.router.navigate([], { relativeTo: this.route, queryParams: {}, replaceUrl: true });
        }
      },
      error: () => {
        this.error = 'Impossible de charger les équipes.';
        this.isLoading = false;
      }
    });
  }

  get totalPlayers(): number {
    return this.teams.reduce((sum, t) => sum + t.players.length, 0);
  }

  get paidCount(): number {
    return this.teams.filter(t => t.isPaid).length;
  }

  getOutfitTagLabel(value: string): string | null {
    const labels: Record<string, string> = {
      yes: 'Tenue : oui',
      lend: 'Tenue : à prêter',
    };
    return labels[value] ?? null;
  }

  openPanel(teamId: number): void {
    this.isPanelOpen = true;
    this.isPanelLoading = true;
    this.panelError = '';
    this.selectedTeam = null;
    this.showDeleteConfirm = false;
    this.deleteError = '';
    this.createAccountMessage = '';
    this.createAccountError = '';
    this.pendingPaymentConfirm = false;
    this.paymentError = '';

    this.http.get<Team>(`${environment.apiUrl}/api/Teams/${teamId}`).subscribe({
      next: (data) => {
        this.selectedTeam = data;
        this.isPanelLoading = false;
      },
      error: () => {
        this.panelError = 'Impossible de charger les détails de l\'équipe.';
        this.isPanelLoading = false;
      }
    });
  }

  closePanel(): void {
    this.isPanelOpen = false;
    this.showDeleteConfirm = false;
    this.deleteError = '';
    this.pendingPaymentConfirm = false;
    this.paymentError = '';
    setTimeout(() => this.selectedTeam = null, 300);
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
    if (!this.selectedTeam) return;
    this.isDeleting = true;
    this.deleteError = '';

    this.http.delete(`${environment.apiUrl}/api/Teams/${this.selectedTeam.id}`).subscribe({
      next: () => {
        this.teams = this.teams.filter(t => t.id !== this.selectedTeam!.id);
        this.applySort();
        this.closePanel();
        this.isDeleting = false;
      },
      error: () => {
        this.deleteError = 'Échec de la suppression de l\'équipe. Réessayez.';
        this.isDeleting = false;
      }
    });
  }

  getAdminLabel(value: string): string {
    const labels: Record<string, string> = {
      none: 'Autre',
      gendarmerie: 'Gendarmerie',
      militaire: 'Militaire',
      penitancier: 'Pénitancier',
      municipale: 'Police Municipale',
      nationale: 'Police Nationale',
      pompier: 'Pompier'
    };
    return labels[value] ?? value;
  }

  getCategoryLabel(value: string): string {
    return CATEGORY_LABELS[value] ?? value;
  }

  sort(field: 'name' | 'version' | 'administration' | 'category'): void {
    if (this.sortField === field) {
      this.sortDir = this.sortDir === 'asc' ? 'desc' : 'asc';
    } else {
      this.sortField = field;
      this.sortDir = 'asc';
    }
    this.applySort();
  }

  applySort(): void {
    this.sortedTeams = [...this.teams].sort((a, b) => {
      const cmp = String(a[this.sortField]).localeCompare(String(b[this.sortField]));
      return this.sortDir === 'asc' ? cmp : -cmp;
    });
  }

  getSortIcon(field: 'name' | 'version' | 'administration' | 'category'): string {
    if (this.sortField !== field) return '↕';
    return this.sortDir === 'asc' ? '↑' : '↓';
  }

  onSortKeydown(event: KeyboardEvent, field: 'name' | 'version' | 'administration' | 'category'): void {
    if (event.key === 'Enter' || event.key === ' ') {
      event.preventDefault();
      this.sort(field);
    }
  }

  getAriaSort(field: 'name' | 'version' | 'administration' | 'category'): 'ascending' | 'descending' | 'none' {
    if (this.sortField !== field) return 'none';
    return this.sortDir === 'asc' ? 'ascending' : 'descending';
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

    this.http.patch(`${environment.apiUrl}/api/Teams/${team.id}/payment`, {
      isPaid: newValue
    }).subscribe({
      next: () => {
        team.isPaid = newValue;
        if (this.selectedTeam?.id === team.id)
          this.selectedTeam.isPaid = newValue;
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

    this.http.post(`${environment.apiUrl}/api/Teams/${team.id}/create-account`, {}).subscribe({
      next: () => {
        this.isCreatingAccount = false;
        this.createAccountMessage = "Email d'activation envoyé.";
        team.hasAccount = true;
        if (this.selectedTeam?.id === team.id) this.selectedTeam.hasAccount = true;
      },
      error: (err) => {
        this.isCreatingAccount = false;
        this.createAccountError = err.status === 409
          ? 'Ce compte est déjà activé.'
          : "Échec de l'envoi de l'email d'activation.";
      }
    });
  }

  get pendingAccountsCount(): number {
    return this.teams.filter(t => !t.accountVerified).length;
  }

  openBulkConfirm(): void {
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

    this.http.post<{ teamId: number; teamName: string; status: string; error?: string }[]>(
      `${environment.apiUrl}/api/Teams/create-account-bulk`, {}
    ).subscribe({
      next: (results) => {
        this.isSendingBulk = false;
        this.showBulkConfirm = false;
        this.bulkResults = results;
        for (const result of results) {
          if (result.status !== BULK_SEND_STATUS.sent) continue;
          const team = this.teams.find(t => t.id === result.teamId);
          if (team) team.hasAccount = true;
          if (this.selectedTeam?.id === result.teamId) this.selectedTeam.hasAccount = true;
        }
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
    return this.bulkResults?.filter(r => r.status === BULK_SEND_STATUS.failed).length ?? 0;
  }

  failedResults(): { teamId: number; teamName: string; status: string; error?: string }[] {
    return this.bulkResults?.filter(r => r.status === BULK_SEND_STATUS.failed) ?? [];
  }
}
