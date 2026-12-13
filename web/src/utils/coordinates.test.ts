import { describe, expect, it } from 'vitest';
import { toDevicePoint } from './coordinates';

describe('toDevicePoint', () => {
  it('maps a scaled portrait screenshot click to native pixels', () => {
    const point = toDevicePoint(337, 736, { left: 274, top: 318, width: 243, height: 540 }, 1080, 2400);
    expect(point).toEqual({ x: 280, y: 1858 });
  });

  it('clamps clicks outside the image into valid pixels', () => {
    const point = toDevicePoint(10, 10, { left: 100, top: 100, width: 200, height: 400 }, 1000, 2000);
    expect(point).toEqual({ x: 0, y: 0 });
  });

  it('returns null for a zero-size image', () => {
    expect(toDevicePoint(10, 10, { left: 0, top: 0, width: 0, height: 0 }, 100, 100)).toBeNull();
  });
});
