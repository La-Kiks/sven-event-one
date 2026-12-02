import { HttpClient } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../core/runtime-env';

import { AnnouncementPreview, AnnouncementProgress } from '../models/announcement';

@Injectable({ providedIn: 'root' })
export class AnnouncementService {

    private readonly apiUrl = `${environment.apiUrl}/api/announcements`;

    constructor(private http: HttpClient) { }

    // The latest announcement; null when there has never been one (the API answers 204).
    getCurrent(): Observable<AnnouncementProgress | null> {
        return this.http.get<AnnouncementProgress | null>(`${this.apiUrl}/current`);
    }

    preview(batchSize: number): Observable<AnnouncementPreview> {
        return this.http.get<AnnouncementPreview>(`${this.apiUrl}/preview`, { params: { batchSize } });
    }

    // With the activation link, the test shows a sample activation block.
    sendTest(subject: string, message: string, toEmail: string, includeActivationLink: boolean): Observable<unknown> {
        return this.http.post(`${this.apiUrl}/test`, { subject, message, toEmail, includeActivationLink });
    }

    // Saves the announcement and sends its first batch at once.
    start(subject: string, message: string, batchSize: number, includeActivationLink: boolean): Observable<AnnouncementProgress> {
        return this.http.post<AnnouncementProgress>(`${this.apiUrl}/start`, { subject, message, batchSize, includeActivationLink });
    }

    pause(id: number): Observable<AnnouncementProgress> {
        return this.http.post<AnnouncementProgress>(`${this.apiUrl}/${id}/pause`, null);
    }

    resume(id: number): Observable<AnnouncementProgress> {
        return this.http.post<AnnouncementProgress>(`${this.apiUrl}/${id}/resume`, null);
    }

    // Final: the remaining teams are not emailed.
    cancel(id: number): Observable<AnnouncementProgress> {
        return this.http.post<AnnouncementProgress>(`${this.apiUrl}/${id}/cancel`, null);
    }
}
