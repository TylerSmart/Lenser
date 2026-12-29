import { MatPaginatorIntl } from '@angular/material/paginator';

export function createCommaPaginatorIntl(): MatPaginatorIntl {
  const intl = new MatPaginatorIntl();
  intl.getRangeLabel = (page: number, pageSize: number, length: number): string => {
    if (length === 0 || pageSize === 0) {
      return `0 of ${length.toLocaleString('en-US')}`;
    }
    const safeLength = Math.max(length, 0);
    const startIndex = page * pageSize;
    const endIndex =
      startIndex < safeLength ? Math.min(startIndex + pageSize, safeLength) : startIndex + pageSize;
    return `${(startIndex + 1).toLocaleString('en-US')} – ${endIndex.toLocaleString('en-US')} of ${safeLength.toLocaleString('en-US')}`;
  };
  return intl;
}
