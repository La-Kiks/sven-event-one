import { Component, EventEmitter, Input, OnChanges, Output, SimpleChanges } from '@angular/core';
import { CommonModule } from '@angular/common';
import { TeamDto as Team } from '../../../models/team-dto';
import { administrationLabel, categoryLabel } from '../team-labels';

type SortField = 'name' | 'version' | 'administration' | 'category' | 'account';

// Ascending puts activated accounts first, then pending ones, then teams with no account.
function accountRank(team: Team): number {
  if (team.accountVerified) return 0;
  return team.hasAccount ? 1 : 2;
}

// Sortable list of all teams. Selecting a row emits its id; the page opens the detail panel.
@Component({
  selector: 'app-teams-table',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './teams-table.component.html',
  styleUrls: ['./teams-table.component.scss']
})
export class TeamsTableComponent implements OnChanges {
  @Input({ required: true }) teams: Team[] = [];
  @Input() selectedTeamId: number | null = null;
  @Output() teamSelected = new EventEmitter<number>();

  sortField: SortField = 'name';
  sortDir: 'asc' | 'desc' = 'asc';
  sortedTeams: Team[] = [];

  readonly getAdminLabel = administrationLabel;
  readonly getCategoryLabel = categoryLabel;

  ngOnChanges(changes: SimpleChanges): void {
    if (changes['teams']) this.applySort();
  }

  sort(field: SortField): void {
    if (this.sortField === field) {
      this.sortDir = this.sortDir === 'asc' ? 'desc' : 'asc';
    } else {
      this.sortField = field;
      this.sortDir = 'asc';
    }
    this.applySort();
  }

  private applySort(): void {
    this.sortedTeams = [...this.teams].sort((a, b) => {
      const cmp = this.sortField === 'account'
        ? accountRank(a) - accountRank(b)
        : String(a[this.sortField]).localeCompare(String(b[this.sortField]));
      return this.sortDir === 'asc' ? cmp : -cmp;
    });
  }

  getSortIcon(field: SortField): string {
    if (this.sortField !== field) return '↕';
    return this.sortDir === 'asc' ? '↑' : '↓';
  }

  onSortKeydown(event: KeyboardEvent, field: SortField): void {
    if (event.key === 'Enter' || event.key === ' ') {
      event.preventDefault();
      this.sort(field);
    }
  }

  getAriaSort(field: SortField): 'ascending' | 'descending' | 'none' {
    if (this.sortField !== field) return 'none';
    return this.sortDir === 'asc' ? 'ascending' : 'descending';
  }
}
