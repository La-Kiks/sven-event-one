import { AfterViewInit, Component, ElementRef, OnDestroy, OnInit, ViewChild } from '@angular/core';
import { CommonModule } from '@angular/common';
import { ActivatedRoute, Router, RouterModule } from '@angular/router';
import { AuthService } from '../../services/auth/auth.service';
import { TeamService } from '../../services/team.service';
import { TeamDto as Team } from '../../models/team-dto';
import { TeamsTableComponent } from './teams-table/teams-table.component';
import { TeamDetailPanelComponent } from './team-detail-panel/team-detail-panel.component';
import { BulkActivationComponent } from './bulk-activation/bulk-activation.component';

// Admin teams page: loads the teams and the selected team, shows the summary,
// and wires the table, the detail panel and the bulk activation together.
@Component({
  selector: 'app-teams',
  standalone: true,
  imports: [CommonModule, RouterModule, TeamsTableComponent, TeamDetailPanelComponent, BulkActivationComponent],
  templateUrl: './teams.component.html',
  styleUrls: ['./teams.component.scss']
})
export class TeamsComponent implements OnInit, AfterViewInit, OnDestroy {
  @ViewChild('topBar') topBarRef?: ElementRef<HTMLElement>;
  private topBarResizeObserver?: ResizeObserver;

  teams: Team[] = [];
  isLoading = true;
  error = '';
  currentUser: { username: string; role: string } | null = null;

  // Panel state
  selectedTeam: Team | null = null;
  isPanelOpen = false;
  isPanelLoading = false;
  panelError = '';

  constructor(
    private teamService: TeamService,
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
    // The custom property is inherited by the detail panel component.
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
    this.teamService.getAll().subscribe({
      next: (data) => {
        this.teams = data;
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

  get pendingAccountsCount(): number {
    return this.teams.filter(t => !t.accountVerified).length;
  }

  openPanel(teamId: number): void {
    this.isPanelOpen = true;
    this.isPanelLoading = true;
    this.panelError = '';
    this.selectedTeam = null;

    this.teamService.getById(teamId).subscribe({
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
    // Keep the team rendered while the panel slides out.
    setTimeout(() => this.selectedTeam = null, 300);
  }

  onTeamDeleted(teamId: number): void {
    this.teams = this.teams.filter(t => t.id !== teamId);
    this.closePanel();
  }

  onPaymentChanged(change: { teamId: number; isPaid: boolean }): void {
    if (this.selectedTeam?.id === change.teamId) this.selectedTeam.isPaid = change.isPaid;
    // A new list makes the table re-sort; the "Payées" count follows.
    this.teams = this.teams.map(t => t.id === change.teamId ? { ...t, isPaid: change.isPaid } : t);
  }

  onAccountCreated(teamId: number): void {
    if (this.selectedTeam?.id === teamId) this.selectedTeam.hasAccount = true;
    // Keeps the table's "Compte" column in step.
    this.teams = this.teams.map(t => t.id === teamId ? { ...t, hasAccount: true } : t);
  }

  onBulkAccountsSent(teamIds: number[]): void {
    for (const teamId of teamIds) {
      const team = this.teams.find(t => t.id === teamId);
      if (team) team.hasAccount = true;
      if (this.selectedTeam?.id === teamId) this.selectedTeam.hasAccount = true;
    }
  }
}
