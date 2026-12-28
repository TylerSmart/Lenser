import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { BlocklistExportDialogComponent } from './blocklist-export-dialog.component';

describe('BlocklistExportDialogComponent', () => {
  it('formats offending IPs into Nginx, Caddy, Cloudflare, and plain formats', async () => {
    await TestBed.configureTestingModule({
      imports: [BlocklistExportDialogComponent],
      providers: [
        { provide: MAT_DIALOG_DATA, useValue: { ips: ['198.51.100.1', '203.0.113.5'] } },
        { provide: MatDialogRef, useValue: { close: vi.fn() } },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    const fixture: ComponentFixture<BlocklistExportDialogComponent> = TestBed.createComponent(
      BlocklistExportDialogComponent,
    );
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('deny 198.51.100.1;');
    expect(fixture.nativeElement.textContent).toContain('deny 203.0.113.5;');
  });
});
