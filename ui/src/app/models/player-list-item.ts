// A row of GET /api/players: a player flattened with its team.
export interface PlayerListItem {
    id: number;
    firstName: string;
    lastName: string;
    email: string;
    phoneNumber: string;
    category: string;
    outfit: string;
    volunteer: boolean;
    teamId: number;
    teamName: string;
}
