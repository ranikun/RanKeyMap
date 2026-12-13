export interface DisplayRect {
  left: number;
  top: number;
  width: number;
  height: number;
}

export interface DevicePoint {
  x: number;
  y: number;
}

/**
 * Converts a pointer position inside the displayed screenshot into Android
 * screenshot pixels. The image may be scaled by CSS but its pixel aspect ratio
 * is preserved, so no axis swap or centering transform is needed here.
 */
export function toDevicePoint(
  clientX: number,
  clientY: number,
  rect: DisplayRect,
  naturalWidth: number,
  naturalHeight: number
): DevicePoint | null {
  if (rect.width <= 0 || rect.height <= 0 || naturalWidth <= 0 || naturalHeight <= 0) {
    return null;
  }

  const rawX = ((clientX - rect.left) / rect.width) * naturalWidth;
  const rawY = ((clientY - rect.top) / rect.height) * naturalHeight;
  return {
    x: Math.max(0, Math.min(naturalWidth - 1, Math.round(rawX))),
    y: Math.max(0, Math.min(naturalHeight - 1, Math.round(rawY)))
  };
}
