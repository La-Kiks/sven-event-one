import { Component, OnDestroy, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterModule } from '@angular/router';
import { EMPTY, Subject, Subscription, catchError, debounceTime, switchMap } from 'rxjs';
import { AnnouncementService } from '../../services/announcement.service';
import { AnnouncementPreview, AnnouncementProgress } from '../../models/announcement';
import { AuthService } from '../../services/auth/auth.service';

const parisDateTime = new Intl.DateTimeFormat('fr-FR', {
  timeZone: 'Europe/Paris',
  dateStyle: 'long',
  timeStyle: 'short'
});

@Component({
  selector: 'app-announcement',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterModule],
  templateUrl: './announcement.component.html',
  styleUrl: './announcement.component.scss'
})
export class AnnouncementComponent implements OnInit, OnDestroy {
  readonly maxSubjectLength = 200;
  readonly maxMessageLength = 10000;
  readonly minBatchSize = 1;
  readonly maxBatchSize = 100;

  currentUser: { username: string; role: string } | null = null;

  // The announcement in progress; while there is one, the page shows its progress
  // instead of the composer.
  isLoadingCurrent = true;
  loadError = '';
  current: AnnouncementProgress | null = null;

  subject = '';
  message = '';
  batchSize = 20;

  preview: AnnouncementPreview | null = null;
  previewError = '';
  private readonly batchSizeChanges = new Subject<number>();
  private previewSub?: Subscription;

  testEmail = '';
  isSendingTest = false;
  testSuccess = '';
  testError = '';

  isLoadingConfirm = false;
  confirmPreview: AnnouncementPreview | null = null;
  isStarting = false;
  startError = '';

  constructor(private announcementService: AnnouncementService, public authService: AuthService) {
    this.currentUser = this.authService.getCurrentUser();
  }

  ngOnInit(): void {
    this.previewSub = this.batchSizeChanges.pipe(
      debounceTime(250),
      switchMap(size => this.announcementService.preview(size).pipe(
        catchError(() => {
          this.preview = null;
          this.previewError = "Impossible de calculer l'aperçu.";
          return EMPTY;
        })
      ))
    ).subscribe(p => {
      this.preview = p;
      this.previewError = '';
    });
    this.loadCurrent();
  }

  ngOnDestroy(): void {
    this.previewSub?.unsubscribe();
  }

  loadCurrent(): void {
    this.isLoadingCurrent = true;
    this.loadError = '';
    this.announcementService.getCurrent().subscribe({
      next: (current) => {
        this.isLoadingCurrent = false;
        this.current = current;
        if (!current) this.onBatchSizeChange();
      },
      error: () => {
        this.isLoadingCurrent = false;
        this.loadError = "Impossible de charger l'annonce en cours. Réessayez.";
      }
    });
  }

  get canSend(): boolean {
    return this.subject.trim().length > 0 && this.message.trim().length > 0;
  }

  get isBatchSizeValid(): boolean {
    return Number.isInteger(this.batchSize)
      && this.batchSize >= this.minBatchSize
      && this.batchSize <= this.maxBatchSize;
  }

  onBatchSizeChange(): void {
    this.confirmPreview = null;
    if (this.isBatchSizeValid) {
      this.batchSizeChanges.next(this.batchSize);
    } else {
      this.preview = null;
    }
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

  // Fresh counts for the confirm box, so it matches the teams registered right now.
  openConfirm(): void {
    if (!this.canSend || !this.isBatchSizeValid) return;
    this.isLoadingConfirm = true;
    this.startError = '';

    this.announcementService.preview(this.batchSize).subscribe({
      next: (p) => {
        this.isLoadingConfirm = false;
        if (p.teams === 0) {
          this.startError = 'Aucune équipe inscrite : rien à envoyer.';
          return;
        }
        this.preview = p;
        this.confirmPreview = p;
      },
      error: () => {
        this.isLoadingConfirm = false;
        this.startError = "Impossible de calculer l'aperçu. Réessayez.";
      }
    });
  }

  cancelConfirm(): void {
    this.confirmPreview = null;
  }

  start(): void {
    this.isStarting = true;
    this.startError = '';

    this.announcementService.start(this.subject, this.message, this.batchSize).subscribe({
      next: (progress) => {
        this.isStarting = false;
        this.confirmPreview = null;
        this.current = progress;
      },
      error: (err) => {
        this.isStarting = false;
        if (err.status === 409) {
          // Another announcement is already in progress: show it.
          this.confirmPreview = null;
          this.loadCurrent();
          return;
        }
        this.startError = (err.status === 400 && err.error?.error)
          ? err.error.error
          : "Le démarrage a échoué. Rechargez la page pour voir si le premier lot est parti avant de réessayer.";
      }
    });
  }

  formatDate(value: string | null): string {
    return value ? parisDateTime.format(new Date(value)) : '';
  }

  get reachedPercent(): number {
    if (!this.current || this.current.teamsTotal === 0) return 0;
    return Math.round(100 * this.current.teamsReached / this.current.teamsTotal);
  }
}
