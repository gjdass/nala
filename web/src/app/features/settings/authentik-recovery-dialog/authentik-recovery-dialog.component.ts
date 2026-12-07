import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { TranslocoPipe } from '@jsverse/transloco';
import {
  AdminUser,
  AuthentikRecoveryAction,
  AuthentikRecoveryStatus,
} from '../../../core/admin/admin.models';
import { AdminService } from '../../../core/admin/admin.service';
import { DateTimePipe } from '../../../core/i18n/date-time';

@Component({
  selector: 'nala-authentik-recovery-dialog',
  imports: [
    DateTimePipe,
    MatButtonModule,
    MatCheckboxModule,
    MatDialogModule,
    MatFormFieldModule,
    MatInputModule,
    ReactiveFormsModule,
    TranslocoPipe,
  ],
  templateUrl: './authentik-recovery-dialog.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AuthentikRecoveryDialogComponent {
  private readonly admin = inject(AdminService);
  private readonly dialog = inject<MatDialogRef<AuthentikRecoveryDialogComponent, boolean>>(MatDialogRef);
  protected readonly user = inject<AdminUser>(MAT_DIALOG_DATA);
  protected readonly status = signal<AuthentikRecoveryStatus | null>(null);
  protected readonly action = signal<AuthentikRecoveryAction | null>(null);
  protected readonly busy = signal(false);
  protected readonly failed = signal(false);
  protected readonly form = new FormGroup({
    password: new FormControl('', { nonNullable: true, validators: Validators.required }),
    verified: new FormControl(false, { nonNullable: true }),
  });

  constructor() {
    this.admin.authentikRecovery(this.user.id).subscribe({
      next: (status) => this.status.set(status),
      error: () => this.failed.set(true),
    });
  }

  protected choose(action: AuthentikRecoveryAction): void {
    this.action.set(action);
    this.form.reset();
    this.failed.set(false);
  }

  protected confirm(): void {
    const status = this.status();
    const action = this.action();
    const { password, verified } = this.form.getRawValue();
    if (!status || !action || this.busy() || this.form.invalid || (action === 'start' && !verified)) {
      return;
    }

    this.busy.set(true);
    this.failed.set(false);
    this.admin
      .manageAuthentikRecovery(this.user.id, action, status.requestToken, password, verified)
      .subscribe({
        next: () => this.dialog.close(true),
        error: () => {
          this.busy.set(false);
          this.form.controls.password.reset();
          this.failed.set(true);
        },
      });
  }
}
