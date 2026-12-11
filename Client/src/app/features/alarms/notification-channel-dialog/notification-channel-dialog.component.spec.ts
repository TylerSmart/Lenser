import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialogRef } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of } from 'rxjs';
import { NotificationChannelService } from '../../../core/services/notification-channel/notification-channel.service';
import { NotificationChannelDialogComponent } from './notification-channel-dialog.component';

describe('NotificationChannelDialogComponent', () => {
  let fixture: ComponentFixture<NotificationChannelDialogComponent>;
  let mockService: { createChannel: ReturnType<typeof vi.fn> };

  beforeEach(async () => {
    mockService = {
      createChannel: vi.fn().mockReturnValue(of({ id: 'ch-1', name: 'Ops ntfy' })),
    };

    await TestBed.configureTestingModule({
      imports: [NotificationChannelDialogComponent],
      providers: [
        { provide: NotificationChannelService, useValue: mockService },
        { provide: MatDialogRef, useValue: { close: vi.fn() } },
        { provide: MatSnackBar, useValue: { open: vi.fn() } },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(NotificationChannelDialogComponent);
    fixture.detectChanges();
  });

  it('creates an ntfy notification channel on valid submit', () => {
    fixture.componentInstance['form'].patchValue({
      name: 'Ops ntfy',
      endpointUrl: 'mock://ntfy.mock.local/ops',
    });
    fixture.componentInstance.submit();
    expect(mockService.createChannel).toHaveBeenCalled();
  });

  it('creates a Discord webhook notification channel', () => {
    fixture.componentInstance['form'].patchValue({
      name: 'Ops Discord',
      channelType: 4,
      endpointUrl: 'mock://discord.mock.local/api/webhooks/1/tok',
    });
    fixture.componentInstance.submit();
    expect(mockService.createChannel).toHaveBeenCalledWith(
      expect.objectContaining({
        name: 'Ops Discord',
        channelType: 4,
        endpointUrl: 'mock://discord.mock.local/api/webhooks/1/tok',
      }),
    );
  });
});
