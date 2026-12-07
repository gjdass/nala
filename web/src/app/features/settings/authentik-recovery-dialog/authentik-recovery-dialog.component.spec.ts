import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { translocoTesting } from '../../../testing/transloco-testing';
import { AuthentikRecoveryDialogComponent } from './authentik-recovery-dialog.component';

describe('AuthentikRecoveryDialogComponent', () => {
  it('requires verification and password and sends approval only for the selected caregiver', async () => {
    const close = vi.fn();
    TestBed.configureTestingModule({
      imports: [AuthentikRecoveryDialogComponent, translocoTesting()],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: MAT_DIALOG_DATA, useValue: { id: 'caregiver-id', displayName: 'Caregiver' } },
        { provide: MatDialogRef, useValue: { close } },
      ],
    });
    const fixture = TestBed.createComponent(AuthentikRecoveryDialogComponent);
    fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    const path = '/api/auth/authentik/admin/caregiver-id';
    http.expectOne(path).flush({
      linked: true,
      hasHistory: true,
      canRecover: true,
      recoveryExpiresAt: null,
      requestToken: 'test-csrf',
    });
    const host = fixture.nativeElement as HTMLElement;
    await fixture.whenStable();
    const choose = [...host.querySelectorAll('button')].find(
      (button) => button.textContent?.trim() === 'Approve replacement',
    );
    choose!.click();
    await fixture.whenStable();
    const submit = host.querySelector<HTMLButtonElement>('button[type="submit"]')!;
    expect(submit.disabled).toBe(true);
    const password = host.querySelector<HTMLInputElement>('input[type="password"]')!;
    password.value = 'test-password';
    password.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    expect(submit.disabled).toBe(true);
    host.querySelector<HTMLInputElement>('input[type="checkbox"]')!.click();
    await fixture.whenStable();
    expect(submit.disabled).toBe(false);
    submit.click();
    const request = http.expectOne(path + '/start');
    expect(request.request.body.get('verified')).toBe('true');
    expect(request.request.body.get('__RequestVerificationToken')).toBe('test-csrf');
    expect(request.request.body.get('password')).toBe('test-password');
    request.flush(null, { status: 204, statusText: 'No Content' });
    expect(close).toHaveBeenCalledWith(true);
    http.verify();
  });
});
