export type RunnerState = 'Stopped' | 'Running' | 'Paused';
export type ToastKind = 'Info' | 'Success' | 'Warning' | 'Error';

export interface DeviceDto {
  serial: string;
  displayName: string;
  model: string;
  manufacturer: string;
  androidVersion: string;
  sdk: string;
  state: string;
  stateText: string;
  connectionKind: string;
  connectionText: string;
  screenWidth: number | null;
  screenHeight: number | null;
  screenText: string;
  density: number | null;
  transportId: string;
  isOnline: boolean;
}

export interface MappingDto {
  id: string;
  name: string;
  virtualKey: number;
  keyDisplay: string;
  x: number;
  y: number;
  count: number;
  intervalMs: number;
  enabled: boolean;
}

export interface ProfileDto {
  id: string;
  name: string;
  summary: string;
  referenceWidth: number | null;
  referenceHeight: number | null;
  referenceText: string;
  enabledCount: number;
  mappings: MappingDto[];
}

export interface LogDto {
  time: string;
  level: string;
  levelText: string;
  message: string;
}

export interface SettingsDto {
  adbPath: string;
  suppressMappedKeys: boolean;
  ignoreInjectedKeys: boolean;
  rawInputOnly: boolean;
  minimizeToTray: boolean;
  startMinimized: boolean;
  verboseLogging: boolean;
  killAdbOnExit: boolean;
  useNativeHotkeyToast: boolean;
  hotkeyToggle: string;
  hotkeyStop: string;
  minTriggerIntervalMs: number;
}

export interface LanCandidateDto {
  instanceName: string;
  deviceName: string | null;
  serial: string | null;
  apiLevel: string | null;
  host: string;
  connectPort: number | null;
  pairingPort: number | null;
  displayName: string;
  endpoint: string;
  pairingEndpoint: string;
  canConnect: boolean;
  canPair: boolean;
  serialText: string;
  apiText: string;
  pairingText: string;
}

export interface EditorDto {
  isNew: boolean;
  editingId: string;
  name: string;
  virtualKey: number;
  keyDisplay: string;
  hasKey: boolean;
  xText: string;
  yText: string;
  countText: string;
  intervalText: string;
  enabled: boolean;
  isCapturing: boolean;
  validationError: string;
  hasValidationError: boolean;
  headerText: string;
  saveButtonText: string;
}

export interface ScreenshotMetaDto {
  available: boolean;
  width: number;
  height: number;
  info: string;
  version: number;
  serial: string | null;
}

export interface AppState {
  version: string;
  build: string;
  adbReady: boolean;
  adbPath: string;
  adbVersion: string;
  adbSource: string;
  isElevated: boolean;
  elevationText: string;
  isBusy: boolean;
  busyText: string;
  currentPage: string;
  statusText: string;
  runState: RunnerState;
  runStateTitle: string;
  runStateDescription: string;
  triggerCount: number;
  lastTriggerText: string;
  lastTriggerDetail: string;
  profileSummary: string;
  deviceSummaryText: string;
  devices: DeviceDto[];
  selectedDeviceSerial: string | null;
  profiles: ProfileDto[];
  activeProfileId: string | null;
  settings: SettingsDto;
  logs: LogDto[];
  lanCandidates: LanCandidateDto[];
  isScanningLan: boolean;
  lanScanStatus: string;
  screenshot: ScreenshotMetaDto;
  editor: EditorDto;
  toastSequence: number;
  toastMessage: string;
  toastKind: ToastKind;
  configPath: string;
  logDirectory: string;
}

export type SettingsKey =
  | 'adbPath'
  | 'suppressMappedKeys'
  | 'ignoreInjectedKeys'
  | 'rawInputOnly'
  | 'minimizeToTray'
  | 'startMinimized'
  | 'verboseLogging'
  | 'killAdbOnExit'
  | 'useNativeHotkeyToast'
  | 'hotkeyToggle'
  | 'hotkeyStop'
  | 'minTriggerIntervalMs';

export interface WirelessOptions {
  host: string;
  port: number;
  pairingPort: number | null;
  pairingCode: string | null;
}

export interface EditorPayload {
  name: string;
  virtualKey: number;
  x: string;
  y: string;
  count: string;
  intervalMs: string;
  enabled: boolean;
}
