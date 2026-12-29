import { A11yModule } from '@angular/cdk/a11y';
import { DecimalPipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import {
  MAT_DIALOG_DATA,
  MatDialogActions,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatSnackBar } from '@angular/material/snack-bar';

export interface BlocklistExportDialogData {
  readonly ips: readonly string[];
}

type ExportFormat = 'plain' | 'nginx' | 'caddy' | 'cloudflare';

@Component({
  imports: [
    A11yModule,
    DecimalPipe,
    MatButtonModule,
    MatButtonToggleModule,
    MatDialogActions,
    MatDialogContent,
    MatDialogTitle,
    MatIconModule,
  ],
  selector: 'app-blocklist-export-dialog',
  templateUrl: './blocklist-export-dialog.component.html',
  styleUrl: './blocklist-export-dialog.component.scss',
})
export class BlocklistExportDialogComponent {
  protected readonly data = inject<BlocklistExportDialogData>(MAT_DIALOG_DATA);
  private readonly dialogRef = inject(MatDialogRef<BlocklistExportDialogComponent>);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly format = signal<ExportFormat>('nginx');
  protected readonly uniqueIps = computed(() =>
    Array.from(new Set(this.data.ips.map((ip) => ip.trim()).filter(Boolean))),
  );

  protected readonly snippet = computed<string>(() => {
    const ips = this.uniqueIps();
    if (ips.length === 0) {
      return '# No offending IPs detected in the current window.';
    }
    switch (this.format()) {
      case 'plain':
        return ips.join('\n');
      case 'nginx':
        return ips.map((ip) => `deny ${ip};`).join('\n');
      case 'caddy':
        return `@lenser_blocked {\n  remote_ip ${ips.join(' ')}\n}\nabort @lenser_blocked`;
      case 'cloudflare':
        return `(ip.src in {${ips.join(' ')}})`;
    }
  });

  async copySnippet(): Promise<void> {
    try {
      await navigator.clipboard.writeText(this.snippet());
      this.snackBar.open('Blocklist snippet copied to clipboard.', 'Close', { duration: 2400 });
    } catch {
      this.snackBar.open('Copy failed — select and copy manually.', 'Close', { duration: 2500 });
    }
  }

  close(): void {
    this.dialogRef.close();
  }
}
