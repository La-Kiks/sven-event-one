export interface AnnouncementSendResult {
    total: number;
    sent: number;
    failed: number;
    failures: { email: string; error: string }[];
}
