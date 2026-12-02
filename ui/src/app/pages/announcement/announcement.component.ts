import { Component, OnDestroy, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterModule } from '@angular/router';
import { EMPTY, Observable, Subject, Subscription, catchError, debounceTime, switchMap } from 'rxjs';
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

  // The latest announcement. While it is in progress (sending or paused) the page
  // shows its progress instead of the composer; once finished or cancelled, its
  // summary stays above the composer until the next one starts.
  isLoadingCurrent = true;
  loadError = '';
  current: AnnouncementProgress | null = null;

  // Pause / resume / cancel.
  isActing = false;
  actionError = '';
  actionInfo = '';
  confirmingCancel = false;

  subject = '';
  message = '';
  batchSize = 20;
  // Participant 1 of a pending account gets the announcement and their activation link in one email.
  includeActivationLink = true;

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
        this.show(current);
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
    this.announcementService.sendTest(this.subject, this.message, toEmail, this.includeActivationLink).subscribe({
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

    this.announcementService.start(this.subject, this.message, this.batchSize, this.includeActivationLink).subscribe({
      next: (progress) => {
        this.isStarting = false;
        this.confirmPreview = null;
        this.actionInfo = '';
        // The text is saved: a later announcement starts from a blank composer.
        this.subject = '';
        this.message = '';
        this.includeActivationLink = true;
        this.testSuccess = '';
        this.show(progress);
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

  // Sending or paused: the progress view replaces the composer.
  get inProgress(): boolean {
    return this.current?.status === 'sending' || this.current?.status === 'paused';
  }

  get isNextBatchOverdue(): boolean {
    return !!this.current?.nextBatchAt && new Date(this.current.nextBatchAt).getTime() <= Date.now();
  }

  pause(): void {
    this.act(id => this.announcementService.pause(id), 'Annonce mise en pause : aucun lot ne partira avant la reprise.');
  }

  resume(): void {
    this.act(id => this.announcementService.resume(id), 'Envoi repris.');
  }

  askCancel(): void {
    this.actionError = '';
    this.confirmingCancel = true;
  }

  keepAnnouncement(): void {
    this.confirmingCancel = false;
  }

  cancelAnnouncement(): void {
    this.act(id => this.announcementService.cancel(id), 'Annonce annulée : les équipes restantes ne la recevront pas.');
  }

  private act(call: (id: number) => Observable<AnnouncementProgress>, done: string): void {
    if (!this.current || this.isActing) return;
    this.isActing = true;
    this.actionError = '';
    this.actionInfo = '';

    call(this.current.id).subscribe({
      next: (progress) => {
        this.isActing = false;
        this.confirmingCancel = false;
        this.actionInfo = done;
        this.show(progress);
      },
      error: (err) => {
        this.isActing = false;
        this.confirmingCancel = false;
        this.actionError = err.error?.error ?? "L'action a échoué. Rechargez la page et réessayez.";
        // The status may have changed meanwhile (another tab, or the announcement finished).
        if (err.status === 409 || err.status === 404) this.reloadKeepingError();
      }
    });
  }

  private reloadKeepingError(): void {
    this.announcementService.getCurrent().subscribe({
      next: (current) => this.show(current),
      error: () => { }
    });
  }

  private show(progress: AnnouncementProgress | null): void {
    this.current = progress;
    if (!this.inProgress) this.onBatchSizeChange();
  }

  formatDate(value: string | null): string {
    return value ? parisDateTime.format(new Date(value)) : '';
  }

  get reachedPercent(): number {
    if (!this.current || this.current.teamsTotal === 0) return 0;
    return Math.round(100 * this.current.teamsReached / this.current.teamsTotal);
  }
}
