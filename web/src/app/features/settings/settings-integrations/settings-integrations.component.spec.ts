import { TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { of, Subject } from 'rxjs';
import { IntegrationService } from '../../../core/integrations/integration.service';
import { translocoTesting } from '../../../testing/transloco-testing';
import { SettingsIntegrationsComponent } from './settings-integrations.component';

describe('SettingsIntegrationsComponent', () => {
  it('lists connections and revokes just the selected connection after confirmation', async () => {
    const confirmed = new Subject<boolean>();
    const open = vi.fn(() => ({ afterClosed: () => confirmed }));
    const revoke = vi.fn(() => of(undefined));
    const list = vi.fn(() =>
      of([
        { id: 'first', clientName: 'ChatGPT', familyName: 'First family' },
        { id: 'second', clientName: 'Claude', familyName: 'Second family' },
      ]),
    );
    await TestBed.configureTestingModule({
      imports: [SettingsIntegrationsComponent, translocoTesting()],
      providers: [
        { provide: MatDialog, useValue: { open } },
        { provide: IntegrationService, useValue: { list, revoke } },
      ],
    }).compileComponents();

    const fixture = TestBed.createComponent(SettingsIntegrationsComponent);
    await fixture.whenStable();
    const host = fixture.nativeElement as HTMLElement;
    expect(host.textContent).toContain('First family');
    expect(host.textContent).toContain('Second family');
    host.querySelector<HTMLButtonElement>('[data-testid="revoke-first"]')!.click();
    expect(open).toHaveBeenCalledOnce();
    expect(revoke).not.toHaveBeenCalled();

    confirmed.next(true);
    await fixture.whenStable();
    expect(revoke).toHaveBeenCalledWith('first');
    expect(host.textContent).not.toContain('First family');
    expect(host.textContent).toContain('Second family');
  });
});
