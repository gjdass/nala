import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';
import { AuthService } from '../../../core/auth/auth.service';
import { ConsentReview, IntegrationService } from '../../../core/integrations/integration.service';
import { AuthCardComponent } from '../../../shared/ui/auth-card/auth-card.component';

@Component({
  selector: 'nala-integration-consent',
  imports: [
    AuthCardComponent,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    RouterLink,
    TranslocoPipe,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './integration-consent.page.html',
})
export class IntegrationConsentPage {
  private readonly router = inject(Router);
  private readonly auth = inject(AuthService);
  protected readonly request = inject(ActivatedRoute).snapshot.queryParamMap.get('request') ?? '';
  protected readonly review = signal<ConsentReview | null>(null);
  protected readonly failed = signal(false);
  protected readonly switching = signal(false);
  protected readonly familyId = signal('');
  protected readonly fields = computed(() => Object.entries(this.review()?.fields ?? {}));

  constructor() {
    inject(IntegrationService)
      .review(this.request)
      .pipe(takeUntilDestroyed())
      .subscribe({
        next: (review) => {
          this.familyId.set(review.families.length === 1 ? review.families[0].id : '');
          this.review.set(review);
        },
        error: () => this.failed.set(true),
      });
  }

  protected switchAccount(): void {
    this.switching.set(true);
    this.auth.logout().subscribe({
      next: () => {
        void this.router.navigate(['/login'], { queryParams: { integration: this.request } });
      },
      error: () => {
        this.switching.set(false);
        this.failed.set(true);
      },
    });
  }

  protected submit(event: SubmitEvent): void {
    // The native form must follow the OAuth redirect as a top-level browser navigation.
    const submitter = event.submitter as HTMLButtonElement | null;
    if (submitter?.value !== 'deny' && !this.familyId()) {
      event.preventDefault();
    }
  }
}
