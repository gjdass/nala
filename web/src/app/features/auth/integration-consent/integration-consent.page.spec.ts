import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { IntegrationService } from '../../../core/integrations/integration.service';
import { translocoTesting } from '../../../testing/transloco-testing';
import { IntegrationConsentPage } from './integration-consent.page';

describe('IntegrationConsentPage', () => {
  it('shows the reviewed account, client and family and posts the validated fields to Nala', async () => {
    const review = vi.fn(() =>
      of({
        account: { displayName: 'Caregiver', email: 'caregiver@example.test' },
        clientName: 'Claude',
        families: [{ id: 'family-id', name: 'Approved family' }],
        fields: { state: 'oauth-state', __RequestVerificationToken: 'csrf-token' },
      }),
    );
    await TestBed.configureTestingModule({
      imports: [IntegrationConsentPage, translocoTesting()],
      providers: [
        provideRouter([]),
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: { queryParamMap: convertToParamMap({ request: 'protected-ticket' }) },
          },
        },
        { provide: IntegrationService, useValue: { review } },
      ],
    }).compileComponents();

    const fixture = TestBed.createComponent(IntegrationConsentPage);
    await fixture.whenStable();
    const host = fixture.nativeElement as HTMLElement;
    expect(review).toHaveBeenCalledWith('protected-ticket');
    expect(host.textContent).toContain('Claude');
    expect(host.textContent).toContain('Caregiver');
    expect(host.textContent).toContain('Approved family');
    expect(host.textContent).toContain('medication and temperature');
    const form = host.querySelector('form')!;
    expect(form.getAttribute('action')).toBe('/api/oauth/authorize');
    expect(new FormData(form).get('state')).toBe('oauth-state');
    expect(new FormData(form).get('__RequestVerificationToken')).toBe('csrf-token');
    expect(new FormData(form).get('familyId')).toBe('family-id');
  });
});
