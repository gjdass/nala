import { DOCUMENT } from '@angular/common';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { EMPTY, Observable, catchError, finalize, map, of, shareReplay, tap, throwError } from 'rxjs';
import {
  AcceptInvitationResult,
  AuthState,
  ForgotPasswordRequest,
  ForgotPasswordResult,
  Invitation,
  InvitationLookup,
  LoginRequest,
  LoginResult,
  RegisterRequest,
  RegisterResult,
  ResetLink,
  ResetLinkLookup,
  ResetPasswordRequest,
  ResetPasswordResult,
  SetupRequest,
  SetupResult,
} from './auth.models';
import { toFieldErrors } from '../http/field-errors';

const LOGOUT_PENDING = 'nala.logoutPending';
const LOGOUT_SUPERSEDED = 'superseded';
export const SESSION_ENDED = 'nala.sessionEnded';

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly window = inject(DOCUMENT).defaultView;
  private readonly pendingAccount = signal(this.readPendingLogout());
  readonly logoutPending = computed(() => this.pendingAccount() !== null);
  readonly logoutSubmitting = signal(false);
  readonly logoutSuperseded = computed(() => this.pendingAccount() === LOGOUT_SUPERSEDED);

  /** Last known auth state; null until first loaded. */
  readonly state = signal<AuthState | null>(this.logoutPending() ? signedOutState(null) : null);

  /** The request in flight, shared by concurrent callers (e.g. several guards on one route). */
  private loading: Observable<AuthState> | null = null;

  load(): Observable<AuthState> {
    const known = this.state();
    if (known) {
      return of(known);
    }
    this.loading ??= this.http.get<AuthState>('/api/auth/state').pipe(
      tap((state) => this.state.set(state)),
      finalize(() => (this.loading = null)),
      shareReplay(1),
    );
    return this.loading;
  }

  setup(request: SetupRequest): Observable<SetupResult> {
    return this.http.post<AuthState>('/api/auth/setup', request).pipe(
      tap((state) => this.state.set(state)),
      map((): SetupResult => ({ ok: true })),
      catchError((error: HttpErrorResponse) => {
        if (error.status === 403) {
          this.signedOut();
          return of<SetupResult>({ ok: false, errors: { form: 'alreadySetUp' } });
        }
        return of<SetupResult>({ ok: false, errors: toFieldErrors(error) });
      }),
    );
  }

  login(request: LoginRequest): Observable<LoginResult> {
    return this.http.post<AuthState>('/api/auth/login', request).pipe(
      tap((state) => this.state.set(state)),
      map((): LoginResult => ({ ok: true })),
      catchError((error: HttpErrorResponse) =>
        of<LoginResult>({ ok: false, errors: toFieldErrors(error) }),
      ),
    );
  }

  lookupInvitation(token: string): Observable<InvitationLookup> {
    return this.http.get<Invitation>(invitationUrl(token)).pipe(
      map((invitation): InvitationLookup => ({ ok: true, invitation })),
      catchError((error: HttpErrorResponse) =>
        of<InvitationLookup>({ ok: false, code: toFieldErrors(error)['form'] ?? 'unknown' }),
      ),
    );
  }

  /** Creates an account from an invitation and signs it in. */
  register(token: string, request: RegisterRequest): Observable<RegisterResult> {
    return this.http.post<AuthState>(`${invitationUrl(token)}/register`, request).pipe(
      tap((state) => this.state.set(state)),
      map((): RegisterResult => ({ ok: true })),
      catchError((error: HttpErrorResponse) =>
        of<RegisterResult>({ ok: false, errors: toFieldErrors(error) }),
      ),
    );
  }

  /**
   * Accepts an invitation with the signed-in account; `alreadyMember` leaves it unused. `familyName` names the family a
   * new-family invitation creates.
   */
  acceptInvitation(token: string, familyName?: string): Observable<AcceptInvitationResult> {
    const body = familyName === undefined ? {} : { familyName };
    return this.http.post<{ familyId: string }>(`${invitationUrl(token)}/accept`, body).pipe(
      map(({ familyId }): AcceptInvitationResult => ({ ok: true, familyId })),
      catchError((error: HttpErrorResponse) =>
        of<AcceptInvitationResult>({ ok: false, errors: toFieldErrors(error) }),
      ),
    );
  }

  /** "Forgot password": ok whether or not the email has an account; the API emails the link in the background. */
  requestPasswordReset(request: ForgotPasswordRequest): Observable<ForgotPasswordResult> {
    return this.http.post<void>('/api/auth/password-resets', request).pipe(
      map((): ForgotPasswordResult => ({ ok: true })),
      catchError((error: HttpErrorResponse) =>
        of<ForgotPasswordResult>({ ok: false, errors: toFieldErrors(error) }),
      ),
    );
  }

  lookupResetLink(token: string): Observable<ResetLinkLookup> {
    return this.http.get<ResetLink>(resetUrl(token)).pipe(
      map((link): ResetLinkLookup => ({ ok: true, link })),
      catchError((error: HttpErrorResponse) =>
        of<ResetLinkLookup>({ ok: false, code: toFieldErrors(error)['form'] ?? 'unknown' }),
      ),
    );
  }

  /** Sets a new password from a reset link; the user's other sessions end and this device is signed in. */
  resetPassword(token: string, request: ResetPasswordRequest): Observable<ResetPasswordResult> {
    return this.http.post<AuthState>(resetUrl(token), request).pipe(
      tap((state) => this.state.set(state)),
      map((): ResetPasswordResult => ({ ok: true })),
      catchError((error: HttpErrorResponse) =>
        of<ResetPasswordResult>({ ok: false, errors: toFieldErrors(error) }),
      ),
    );
  }

  /** A suspended tab can still hold a previous account in memory. */
  revalidate(): Observable<boolean> {
    const previous = this.state();
    if (!previous?.user || this.logoutPending()) {
      return of(false);
    }
    return this.http.get<AuthState>('/api/auth/state').pipe(
      map((state) => this.state() === previous && state.user?.id !== previous.user?.id),
      catchError(() => of(false)),
    );
  }

  /** Lock locally before requesting server revocation, and keep the lock if offline. */
  logout(): Observable<void> {
    const userId = this.pendingAccount() ?? this.state()?.user?.id;
    if (!userId || this.logoutSuperseded()) {
      return of(undefined);
    }

    const lockUntilConfirmed = this.logoutPending() || this.state()?.authentikEnabled === true;
    if (lockUntilConfirmed) {
      this.setPendingLogout(userId);
      this.signedOut();
    }
    this.logoutSubmitting.set(true);
    return this.http
      .post<void>('/api/auth/logout', null, {
        headers: { 'X-Nala-Account': userId },
      })
      .pipe(
        catchError((error: HttpErrorResponse) => {
          if (error.status === 412 && lockUntilConfirmed) {
            this.setPendingLogout(LOGOUT_SUPERSEDED);
            return EMPTY;
          }
          // The session already ended if the server confirms it has no valid cookie.
          return error.status === 401 && lockUntilConfirmed ? of(undefined) : throwError(() => error);
        }),
        finalize(() => this.logoutSubmitting.set(false)),
        tap(() => {
          this.signedOut();
          this.setPendingLogout(null);
          try {
            this.window?.localStorage.setItem(SESSION_ENDED, String(Date.now()));
          } catch {
            // Tabs will revalidate when the app returns to the foreground.
          }
        }),
      );
  }

  /** The session is gone (logout or expiry); remember instance capabilities for this page. */
  signedOut(): void {
    this.state.set(signedOutState(this.state()));
  }

  continueAfterSupersededLogout(): void {
    if (this.logoutSuperseded()) {
      this.setPendingLogout(null);
      this.window?.location.replace('/login');
    }
  }

  private readPendingLogout(): string | null {
    try {
      return this.window?.sessionStorage.getItem(LOGOUT_PENDING) ?? null;
    } catch {
      return null;
    }
  }

  private setPendingLogout(userId: string | null): void {
    this.pendingAccount.set(userId);
    try {
      if (userId === null) {
        this.window?.sessionStorage.removeItem(LOGOUT_PENDING);
      } else {
        this.window?.sessionStorage.setItem(LOGOUT_PENDING, userId);
      }
    } catch {
      // The in-memory lock still applies on this page.
    }
  }
}

const signedOutState = (previous: AuthState | null): AuthState => ({
  setupRequired: false,
  user: null,
  smtpEnabled: previous?.smtpEnabled ?? false,
  ...(previous?.authentikEnabled ? { authentikEnabled: true } : {}),
});

const invitationUrl = (token: string) => `/api/auth/invitations/${encodeURIComponent(token)}`;
const resetUrl = (token: string) => `/api/auth/password-resets/${encodeURIComponent(token)}`;
