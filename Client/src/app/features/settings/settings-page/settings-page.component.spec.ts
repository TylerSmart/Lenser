import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of } from 'rxjs';
import { AuthService } from '../../../core/services/auth/auth.service';
import { RetentionService } from '../../../core/services/retention/retention.service';
import { SettingsPageComponent } from './settings-page.component';

describe('SettingsPageComponent', () => {
  it('loads storage inspection and runs purgeExpiredNow', async () => {
    const mockRetention = {
      getStorageInspection: vi.fn().mockReturnValue(
        of({
          globalSettings: {
            logRetentionDays: 14,
            requestRetentionDays: 30,
            issueRetentionDays: 90,
            lastPurgeAt: null,
            lastPurgeDeletedRows: 0,
          },
          totalTelemetryRows: 12,
          totalExpiredRows: 4,
          tables: [
            {
              tableName: 'LogEntries',
              category: 'Structured Logs',
              totalRows: 12,
              expiredRows: 4,
              retentionPolicySummary: '14d default TTL',
            },
          ],
          applicationOverrides: [],
        }),
      ),
      updateGlobalSettings: vi.fn(),
      purgeExpired: vi.fn().mockReturnValue(
        of({
          deletedLogs: 4,
          deletedSpans: 0,
          deletedRequests: 0,
          totalDeleted: 4,
          purgedAt: '2026-12-05T00:00:00Z',
        }),
      ),
    };

    await TestBed.configureTestingModule({
      imports: [SettingsPageComponent],
      providers: [
        { provide: RetentionService, useValue: mockRetention },
        {
          provide: AuthService,
          useValue: {
            currentUser: signal({
              id: 'u1',
              email: 'u1@example.com',
              username: 'u1',
              isAdmin: true,
              role: 'Admin',
            }),
            hasRole: () => true,
          },
        },
        {
          provide: MatDialog,
          useValue: { open: vi.fn().mockReturnValue({ afterClosed: () => of(true) }) },
        },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    const fixture: ComponentFixture<SettingsPageComponent> =
      TestBed.createComponent(SettingsPageComponent);
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('LogEntries');
    fixture.componentInstance.purgeExpiredNow();
    fixture.detectChanges();

    expect(mockRetention.purgeExpired).toHaveBeenCalled();
    expect(fixture.nativeElement.textContent).toContain('Purged 4 expired rows');
  });

  it('does not purge expired telemetry when confirmation is cancelled', async () => {
    const mockRetention = {
      getStorageInspection: vi.fn().mockReturnValue(
        of({
          globalSettings: {
            logRetentionDays: 14,
            requestRetentionDays: 30,
            issueRetentionDays: 90,
            lastPurgeAt: null,
            lastPurgeDeletedRows: 0,
          },
          totalTelemetryRows: 12,
          totalExpiredRows: 4,
          tables: [],
          applicationOverrides: [],
        }),
      ),
      updateGlobalSettings: vi.fn(),
      purgeExpired: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [SettingsPageComponent],
      providers: [
        { provide: RetentionService, useValue: mockRetention },
        {
          provide: AuthService,
          useValue: {
            currentUser: signal({
              id: 'u1',
              email: 'u1@example.com',
              username: 'u1',
              isAdmin: true,
              role: 'Admin',
            }),
            hasRole: () => true,
          },
        },
        {
          provide: MatDialog,
          useValue: { open: vi.fn().mockReturnValue({ afterClosed: () => of(false) }) },
        },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    const fixture: ComponentFixture<SettingsPageComponent> =
      TestBed.createComponent(SettingsPageComponent);
    fixture.detectChanges();

    fixture.componentInstance.purgeExpiredNow();

    expect(mockRetention.purgeExpired).not.toHaveBeenCalled();
  });

  it('formats large telemetry counts, byte totals, and purge results with commas', async () => {
    const mockRetention = {
      getStorageInspection: vi.fn().mockReturnValue(
        of({
          globalSettings: {
            logRetentionDays: 14,
            requestRetentionDays: 30,
            issueRetentionDays: 90,
            lastPurgeAt: '2026-12-05T00:00:00Z',
            lastPurgeDeletedRows: 12345,
          },
          totalTelemetryRows: 125430,
          totalExpiredRows: 48210,
          tables: [
            {
              tableName: 'LogEntries',
              category: 'Structured Logs',
              totalRows: 90000,
              expiredRows: 45000,
              retentionPolicySummary: '14d default TTL',
              estimatedSizeBytes: 1023.9 * 1024,
            },
          ],
          applicationOverrides: [],
          totalDatabaseSizeBytes: 1250.5 * 1024 * 1024 * 1024,
          sourceMapArtifactCount: 1042,
          sourceMapDiskBytes: 4200 * 1024,
          expiredSourceMapCount: 1005,
        }),
      ),
      updateGlobalSettings: vi.fn(),
      purgeExpired: vi.fn().mockReturnValue(
        of({
          deletedLogs: 45000,
          deletedSpans: 2000,
          deletedRequests: 1210,
          totalDeleted: 48210,
          purgedAt: '2026-12-05T00:00:00Z',
          hasMoreExpired: true,
        }),
      ),
    };

    await TestBed.configureTestingModule({
      imports: [SettingsPageComponent],
      providers: [
        { provide: RetentionService, useValue: mockRetention },
        {
          provide: AuthService,
          useValue: {
            currentUser: signal({
              id: 'u1',
              email: 'u1@example.com',
              username: 'u1',
              isAdmin: true,
              role: 'Admin',
            }),
            hasRole: () => true,
          },
        },
        {
          provide: MatDialog,
          useValue: { open: vi.fn().mockReturnValue({ afterClosed: () => of(true) }) },
        },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    const fixture: ComponentFixture<SettingsPageComponent> =
      TestBed.createComponent(SettingsPageComponent);
    fixture.detectChanges();

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('12,345 rows');
    expect(text).toContain('125,430');
    expect(text).toContain('48,210');
    expect(text).toContain('90,000');
    expect(text).toContain('45,000 expired');
    expect(text).toContain('1,023.9 KB');
    expect(text).toContain('1,250.50 GB');
    expect(text).toContain('1,042');
    expect(text).toContain('1,005 orphaned');

    fixture.componentInstance.purgeExpiredNow();
    fixture.detectChanges();

    const bannerText = fixture.nativeElement.querySelector(
      '[data-testid="purge-result-banner"]',
    )?.textContent;
    expect(bannerText).toContain('Purged 48,210 expired rows');
    expect(bannerText).toContain('1,210 requests');
    expect(bannerText).toContain('2,000 spans');
    expect(bannerText).toContain('45,000 logs');
    expect(bannerText).toContain('Continuing remaining cleanup in background.');
  });
});
