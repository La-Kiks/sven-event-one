// One entry of the POST /api/teams/create-account-bulk response.
// status is one of BULK_SEND_STATUS (models/bulk-send-status.ts).
export interface BulkAccountResult {
    teamId: number;
    teamName: string;
    status: string;
    error?: string;
}
