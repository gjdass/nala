import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatListModule } from '@angular/material/list';
import { MatSnackBar } from '@angular/material/snack-bar';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { filter, switchMap, take } from 'rxjs';
import {
  IntegrationConnection,
  IntegrationService,
} from '../../../core/integrations/integration.service';
import { ConfirmDialogComponent } from '../../../shared/ui/confirm-dialog/confirm-dialog.component';

@Component({
  selector: 'nala-settings-integrations',
  imports: [MatButtonModule, MatListModule, TranslocoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './settings-integrations.component.html',
})
export class SettingsIntegrationsComponent {
  private readonly integrations = inject(IntegrationService);
  private readonly dialog = inject(MatDialog);
  private readonly transloco = inject(TranslocoService);
  private readonly snackbar = inject(MatSnackBar);
  protected readonly connections = signal<readonly IntegrationConnection[] | null>(null);
  protected readonly failed = signal(false);

  constructor() {
    this.integrations
      .list()
      .pipe(takeUntilDestroyed())
      .subscribe({
        next: (connections) => this.connections.set(connections),
        error: () => this.failed.set(true),
      });
  }

  protected revoke(connection: IntegrationConnection): void {
    this.dialog
      .open(ConfirmDialogComponent, {
        data: {
          title: this.transloco.translate('integrations.revokeTitle', connection),
          text: this.transloco.translate('integrations.revokeText'),
          confirm: this.transloco.translate('integrations.revoke'),
          cancel: this.transloco.translate('integrations.cancel'),
        },
      })
      .afterClosed()
      .pipe(
        take(1),
        filter(Boolean),
        switchMap(() => this.integrations.revoke(connection.id)),
      )
      .subscribe({
        next: () => {
          this.connections.update((rows) => rows?.filter((row) => row.id !== connection.id) ?? []);
          this.notify('integrations.revoked');
        },
        error: () => this.notify('integrations.revokeFailed'),
      });
  }

  private notify(key: string): void {
    this.snackbar.open(this.transloco.translate(key), undefined, { duration: 3000 });
  }
}
