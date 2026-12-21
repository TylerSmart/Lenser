export type NotificationType = 0 | 1 | 2 | 3 | 4;

export const NotificationTypes = {
  General: 0 as NotificationType,
  AlarmCritical: 1 as NotificationType,
  AlarmWarning: 2 as NotificationType,
  AlarmInfo: 3 as NotificationType,
  ObservabilityDigest: 4 as NotificationType,
} as const;

export interface UserNotificationDto {
  readonly id: string;
  readonly type: NotificationType;
  readonly title: string;
  readonly body: string;
  readonly actionUrl: string | null;
  readonly isRead: boolean;
  readonly readAt: string | null;
  readonly createdAt: string;
}

export interface NotificationFeedDto {
  readonly unreadCount: number;
  readonly items: readonly UserNotificationDto[];
}

export interface UnreadCountDto {
  readonly unreadCount: number;
}

export interface UserNotificationPreferenceDto {
  readonly notifyOnGeneral: boolean;
  readonly notifyOnAlarmCritical: boolean;
  readonly notifyOnAlarmWarning: boolean;
  readonly notifyOnAlarmInfo: boolean;
  readonly notifyOnDigest: boolean;
  readonly enableWebPush: boolean;
  readonly quietHoursStartUtc: number | null;
  readonly quietHoursEndUtc: number | null;
  readonly timeZoneId?: string | null;
}

export type UpdateNotificationPreferencesRequest = UserNotificationPreferenceDto;
