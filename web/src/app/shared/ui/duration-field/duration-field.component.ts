import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import {
  AbstractControl,
  FormControl,
  FormGroup,
  ReactiveFormsModule,
  ValidationErrors,
  Validators,
} from '@angular/forms';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { TranslocoPipe } from '@jsverse/transloco';
import { map, startWith, switchMap } from 'rxjs';

/** The longest duration that can be typed: 4 h (spec 05). */
export const DURATION_MAX_SECONDS = 4 * 60 * 60;

const MAX_MINUTES = DURATION_MAX_SECONDS / 60;
const MAX_HOURS = DURATION_MAX_SECONDS / 3600;

/**
 * Under 1 h the duration is typed as minutes and seconds (hours disabled); from 1 h as hours and
 * minutes (seconds disabled, reset to 0). A disabled part keeps its value in `getRawValue()`.
 */
export type DurationGroup = FormGroup<{
  hours: FormControl<number | null>;
  minutes: FormControl<number | null>;
  seconds: FormControl<number | null>;
}>;

/** The typed duration in seconds; an empty part counts as 0. Call only on a valid group. */
export function durationSeconds(group: DurationGroup): number {
  const { hours, minutes, seconds } = group.getRawValue();
  return (hours ?? 0) * 3600 + (minutes ?? 0) * 60 + (seconds ?? 0);
}

const notTooLong = (group: AbstractControl): ValidationErrors | null =>
  durationSeconds(group as DurationGroup) > DURATION_MAX_SECONDS ? { tooLong: true } : null;

const part = (value: number, max: number, disabled = false) =>
  new FormControl<number | null>({ value, disabled }, [
    Validators.min(0),
    Validators.max(max),
    Validators.pattern(/^\d+$/),
  ]);

/**
 * The controls of a duration field holding `seconds`, 4 h at most: under 1 h, minutes 0–240 and
 * seconds 0–59; from 1 h, hours 0–4 and minutes 0–59, the seconds reset to 0.
 */
export function durationGroup(seconds = 0): DurationGroup {
  const whole = Math.max(0, Math.floor(seconds));
  const controls =
    whole >= 3600
      ? {
          hours: part(Math.floor(whole / 3600), MAX_HOURS),
          minutes: part(Math.floor((whole % 3600) / 60), 59),
          seconds: part(0, 59, true),
        }
      : {
          hours: part(0, MAX_HOURS, true),
          minutes: part(Math.floor(whole / 60), MAX_MINUTES),
          seconds: part(whole % 60, 59),
        };
  return new FormGroup(controls, { validators: notTooLong });
}

/**
 * A duration typed as minutes and seconds, or hours and minutes from 1 h, side by side (spec 04 "duration field"; behind the
 * timers' durations). Bound to a `durationGroup()`.
 */
@Component({
  selector: 'nala-duration-field',
  imports: [MatFormFieldModule, MatInputModule, ReactiveFormsModule, TranslocoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './duration-field.component.html',
  styleUrl: './duration-field.component.scss',
})
export class DurationFieldComponent {
  readonly group = input.required<DurationGroup>();

  private readonly status = toSignal(
    toObservable(this.group).pipe(
      switchMap((group) =>
        group.events.pipe(
          startWith(null),
          map(() => group.errors),
        ),
      ),
    ),
  );
  protected readonly tooLong = computed(() => !!this.status()?.['tooLong']);
  protected readonly inHours = computed(() => this.group().controls.hours.enabled);

  /** A focused part is selected, so typing replaces it. */
  protected selectAll(event: FocusEvent): void {
    (event.target as HTMLInputElement).select();
  }
}
