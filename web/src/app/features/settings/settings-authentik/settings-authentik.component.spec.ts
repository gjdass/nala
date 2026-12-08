import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { translocoTesting } from '../../../testing/transloco-testing';
import { SettingsAuthentikComponent } from './settings-authentik.component';

describe('SettingsAuthentikComponent', () => {
  it('posts the exact displayed review and antiforgery token for confirmation', async () => {
    await TestBed.configureTestingModule({
      imports: [SettingsAuthentikComponent, translocoTesting()],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { queryParamMap: convertToParamMap({ authentik: 'review' }) } },
        },
      ],
    }).compileComponents();

    const fixture = TestBed.createComponent(SettingsAuthentikComponent);
    fixture.componentRef.setInput('localAccount', 'caregiver@example.com');
    fixture.detectChanges();
    TestBed.inject(HttpTestingController).expectOne('/api/auth/authentik').flush({
      linked: false,
      account: 'provider-user',
      reviewId: 'review-id',
      requestToken: 'csrf-token',
    });
    await fixture.whenStable();
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    expect(host.textContent).toContain('caregiver@example.com');
    expect(host.textContent).toContain('provider-user');
    const form = host.querySelector<HTMLFormElement>('form[action$="/confirm"]')!;
    expect(new FormData(form).get('reviewId')).toBe('review-id');
    expect(new FormData(form).get('__RequestVerificationToken')).toBe('csrf-token');
    expect(host.querySelector('input[type="password"]')).toBeNull();
  });

  it('withholds replacement until the administrator has approved it', async () => {
    await TestBed.configureTestingModule({
      imports: [SettingsAuthentikComponent, translocoTesting()],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap({}) } } },
      ],
    }).compileComponents();

    const fixture = TestBed.createComponent(SettingsAuthentikComponent);
    fixture.componentRef.setInput('localAccount', 'caregiver@example.com');
    fixture.detectChanges();
    TestBed.inject(HttpTestingController).expectOne('/api/auth/authentik').flush({
      linked: false,
      recoveryRequired: true,
      recoveryExpiresAt: null,
      requestToken: 'csrf-token',
    });
    await fixture.whenStable();
    fixture.detectChanges();
    const host = fixture.nativeElement as HTMLElement;
    expect(host.textContent).toContain('Ask your administrator to approve a replacement link.');
    expect(host.querySelector('form[action$="/start"]')).toBeNull();
  });
});
