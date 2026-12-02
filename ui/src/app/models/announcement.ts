export interface AnnouncementFailure {
    email: string;
    teamName: string;
    error: string;
    lastAttemptAt: string;
}

// sending and paused are in progress; finished and cancelled are ended.
export type AnnouncementStatus = 'sending' | 'paused' | 'finished' | 'cancelled';

// The latest announcement, whatever its status (GET /api/announcements/current),
// or the answer to start, pause, resume and cancel.
export interface AnnouncementProgress {
    id: number;
    subject: string;
    message: string;
    batchSize: number;
    // Participant 1 of a pending account gets the announcement and their activation link in one email.
    includeActivationLink: boolean;
    status: AnnouncementStatus;
    startedAt: string;
    lastBatchAt: string | null;
    // lastBatchAt + 24 h while sending; null when paused or ended.
    nextBatchAt: string | null;
    batchesSent: number;
    totalBatches: number;
    teamsTotal: number;
    teamsReached: number;
    failures: AnnouncementFailure[];
}

// What starting now would take, for a draft batch size.
export interface AnnouncementPreview {
    teams: number;
    addresses: number;
    batches: number;
    // Teams whose account is pending (none yet, or not activated).
    pendingAccounts: number;
}
