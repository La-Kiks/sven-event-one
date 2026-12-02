export interface AnnouncementFailure {
    email: string;
    teamName: string;
    error: string;
    lastAttemptAt: string;
}

// The announcement in progress (GET /api/announcements/current).
export interface AnnouncementProgress {
    id: number;
    subject: string;
    message: string;
    batchSize: number;
    status: 'sending';
    startedAt: string;
    lastBatchAt: string | null;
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
}
