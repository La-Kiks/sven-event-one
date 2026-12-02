import { HttpClient } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../core/runtime-env';

import { PlayerListItem } from '../models/player-list-item';

@Injectable({ providedIn: 'root' })
export class PlayerService {

    private readonly apiUrl = `${environment.apiUrl}/api/players`;

    constructor(private http: HttpClient) { }

    getAll(): Observable<PlayerListItem[]> {
        return this.http.get<PlayerListItem[]>(this.apiUrl);
    }
}
