import { HttpClient } from "@angular/common/http";
import { Injectable } from "@angular/core";
import { firstValueFrom, Observable } from "rxjs";
import { environment } from "../core/runtime-env";

import { CreateTeamWithPlayersRequest, UpdateTeamWithPlayersRequest } from '../models/create-team-request';
import { CreateTeamResponse } from '../models/create-team-response';
import { TeamDto } from '../models/team-dto';
import { BulkAccountResult } from '../models/bulk-account-result';

@Injectable({
    providedIn: 'root'
})

export class TeamService {

    private readonly apiUrl = `${environment.apiUrl}/api/teams`;

    constructor(private http: HttpClient) { }

    createTeam(
        payload: CreateTeamWithPlayersRequest
    ): Observable<CreateTeamResponse> {
        return this.http.post<CreateTeamResponse>(`${this.apiUrl}/create-team`, payload);
    }

    getMyTeam(): Observable<TeamDto> {
        return this.http.get<TeamDto>(`${this.apiUrl}/my-team`);
    }

    updateMyTeam(payload: UpdateTeamWithPlayersRequest): Observable<unknown> {
        return this.http.put(`${this.apiUrl}/my-team`, payload);
    }

    getAll(): Observable<TeamDto[]> {
        return this.http.get<TeamDto[]>(`${this.apiUrl}/teams`);
    }

    getById(teamId: number): Observable<TeamDto> {
        return this.http.get<TeamDto>(`${this.apiUrl}/${teamId}`);
    }

    deleteTeam(teamId: number): Observable<unknown> {
        return this.http.delete(`${this.apiUrl}/${teamId}`);
    }

    setPaymentStatus(teamId: number, isPaid: boolean): Observable<unknown> {
        return this.http.patch(`${this.apiUrl}/${teamId}/payment`, { isPaid });
    }

    createAccount(teamId: number): Observable<unknown> {
        return this.http.post(`${this.apiUrl}/${teamId}/create-account`, {});
    }

    createAccountsBulk(): Observable<BulkAccountResult[]> {
        return this.http.post<BulkAccountResult[]>(`${this.apiUrl}/create-account-bulk`, {});
    }
}
