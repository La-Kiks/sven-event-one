import { HttpClient } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../core/runtime-env';

import { AnnouncementSendResult } from '../models/announcement-send-result';

@Injectable({ providedIn: 'root' })
export class AnnouncementService {

    private readonly apiUrl = `${environment.apiUrl}/api/announcements`;

    constructor(private http: HttpClient) { }

    sendTest(subject: string, message: string, toEmail: string): Observable<unknown> {
        return this.http.post(`${this.apiUrl}/test`, { subject, message, toEmail });
    }

    getRecipientCount(): Observable<{ count: number }> {
        return this.http.get<{ count: number }>(`${this.apiUrl}/recipients`);
    }

    sendToAll(subject: string, message: string): Observable<AnnouncementSendResult> {
        return this.http.post<AnnouncementSendResult>(`${this.apiUrl}/send`, { subject, message });
    }
}
