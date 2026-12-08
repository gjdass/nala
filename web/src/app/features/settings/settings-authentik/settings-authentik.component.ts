import { httpResource } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, inject, input } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { ActivatedRoute } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

interface AuthentikLinkStatus {
  linked: boolean;
  recoveryRequired: boolean;
  recoveryExpiresAt: string | null;
  account: string | null;
  reviewId: string | null;
  requestToken: string;
}

@Component({
  selector: 'nala-settings-authentik',
  imports: [MatButtonModule, MatFormFieldModule, MatInputModule, TranslocoPipe],
  templateUrl: './settings-authentik.component.html',
  styleUrl: './settings-authentik.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SettingsAuthentikComponent {
  readonly localAccount = input.required<string>();

  protected readonly outcome = inject(ActivatedRoute).snapshot.queryParamMap.get('authentik');
  protected readonly status = httpResource<AuthentikLinkStatus>(() => '/api/auth/authentik');
}
