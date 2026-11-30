import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { CurrentUser } from '../auth/auth.models';

export interface ConsentReview {
  clientName: string;
  account: CurrentUser | null;
  families: readonly { id: string; name: string }[];
  fields: Readonly<Record<string, string>>;
}

export interface IntegrationConnection {
  id: string;
  clientName: string;
  familyName: string;
}

@Injectable({ providedIn: 'root' })
export class IntegrationService {
  private readonly http = inject(HttpClient);

  review(request: string) {
    return this.http.get<ConsentReview>('/api/integrations/consent', { params: { request } });
  }

  list() {
    return this.http.get<readonly IntegrationConnection[]>('/api/integrations');
  }

  revoke(id: string) {
    return this.http.delete<void>(`/api/integrations/${encodeURIComponent(id)}`);
  }
}
