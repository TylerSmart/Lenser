import { createCommaPaginatorIntl } from './paginator-intl';

describe('createCommaPaginatorIntl', () => {
  it('formats zero and multi-thousand paginator range labels with commas', () => {
    const intl = createCommaPaginatorIntl();

    expect(intl.getRangeLabel(0, 25, 0)).toBe('0 of 0');
    expect(intl.getRangeLabel(0, 25, 1234)).toBe('1 – 25 of 1,234');
    expect(intl.getRangeLabel(49, 25, 1234)).toBe('1,226 – 1,234 of 1,234');
    expect(intl.getRangeLabel(0, 100, 1000000)).toBe('1 – 100 of 1,000,000');
  });
});
