import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { IntegrationService } from './integration.service';

describe('IntegrationService', () => {
  it('uses same-origin endpoints for reviewing consent, listing and revoking', () => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    const service = TestBed.inject(IntegrationService);
    const http = TestBed.inject(HttpTestingController);

    service.review('protected-ticket').subscribe();
    const review = http.expectOne('/api/integrations/consent?request=protected-ticket');
    expect(review.request.method).toBe('GET');
    review.flush({ account: null, clientName: 'ChatGPT', families: [], fields: {} });

    service.list().subscribe();
    const list = http.expectOne('/api/integrations');
    expect(list.request.method).toBe('GET');
    list.flush([]);

    service.revoke('grant-id').subscribe();
    const revoke = http.expectOne('/api/integrations/grant-id');
    expect(revoke.request.method).toBe('DELETE');
    revoke.flush(null, { status: 204, statusText: 'No Content' });
    http.verify();
  });
});
