// Shapes of the MillPulse API and SignalR messages. Enum values arrive as camelCase strings.

export type MachineState = 'offline' | 'running' | 'idle' | 'stopped';

export type StopCode =
  | 'none'
  | 'doffing'
  | 'countChange'
  | 'mechanical'
  | 'electrical'
  | 'materialShortage'
  | 'qualityStop'
  | 'powerFailure';

export type MachineKind = 'blowRoom' | 'card' | 'drawFrame' | 'speedFrame' | 'ringFrame' | 'autoconer';

export interface FloorLayout {
  plantName: string;
  timeZone: string;
  sections: SectionLayout[];
}

export interface SectionLayout {
  id: number;
  code: string;
  name: string;
  kind: MachineKind;
  kindLabel: string;
  columns: number;
  speedLabel: string;
  speedUnit: string;
  breaksLabel: string;
  machines: MachineLayout[];
}

export interface MachineLayout {
  id: number;
  code: string;
  position: number;
  ratedSpeed: number;
  ratedOutputKgPerHour: number;
}

export interface MachineSnapshot {
  id: number;
  state: MachineState;
  stopCode: StopCode;
  /** ISO timestamp of the last state change. */
  stateSince: string;
  speed: number;
  /** Output as a fraction of rated output, averaged over about two minutes. */
  efficiency: number;
  breaksPerHour: number;
  temperatureC: number;
  humidityPct: number;
}

export interface FloorTotals {
  at: string;
  running: number;
  idle: number;
  stopped: number;
  offline: number;
  efficiency: number;
  yarnKgPerHour: number;
  shiftName: string;
  shiftStart: string;
  shiftEnd: string;
  shiftYarnKg: number;
}

/** A full snapshot (after connecting) or a delta (pushed twice a second) of the live floor. */
export interface FloorUpdate {
  machines: MachineSnapshot[];
  totals: FloorTotals;
}

export interface ScenarioResult {
  message: string;
}

export const STOP_REASONS: Record<StopCode, string> = {
  none: 'Running',
  doffing: 'Doffing',
  countChange: 'Count change',
  mechanical: 'Mechanical fault',
  electrical: 'Electrical fault',
  materialShortage: 'Waiting for material',
  qualityStop: 'Quality stop',
  powerFailure: 'Power failure',
};

export const STATE_LABELS: Record<MachineState, string> = {
  running: 'Running',
  idle: 'Planned stop',
  stopped: 'Breakdown',
  offline: 'Offline',
};

// Shift reports

export interface Oee {
  oee: number;
  availability: number;
  performance: number | null;
  quality: number | null;
  plannedHours: number;
  fullyProductiveHours: number;
  downtimeLossHours: number;
  speedLossHours: number;
  qualityLossHours: number;
}

export interface ShiftSummary {
  date: string;
  shift: string;
  start: string;
  end: string;
  oee: number | null;
}

export interface SectionReport {
  code: string;
  name: string;
  kind: MachineKind;
  machines: number;
  oee: Oee;
  outputKg: number;
  wasteKg: number;
}

export interface HourReport {
  hour: number;
  start: string;
  oee: number | null;
  availability: number | null;
  yarnKg: number;
}

export interface LossReport {
  reason: StopCode;
  planned: boolean;
  minutes: number;
  stops: number;
  /** Of the stop time operators were asked to explain, the share they did; null when none needed asking. */
  confirmedShare: number | null;
}

export interface MachineReport {
  id: number;
  code: string;
  sectionCode: string;
  oee: Oee;
  outputKg: number;
  wasteKg: number;
  breaks: number;
  stops: number;
  downtimeMinutes: number;
  mainReason: StopCode | null;
}

export interface ShiftReport {
  plantName: string;
  timeZone: string;
  date: string;
  shift: string;
  start: string;
  end: string;
  inProgress: boolean;
  dataUntil: string;
  plant: Oee;
  yarnKg: number;
  wasteKg: number;
  /** Share of breakdown time needing a reason that an operator confirmed; null when no stop needed one. */
  reasonsConfirmed: number | null;
  sections: SectionReport[];
  hours: HourReport[];
  losses: LossReport[];
  machines: MachineReport[];
}

// Downtime reasons from the floor

export interface DowntimeEvent {
  id: number;
  machineId: number;
  machineCode: string;
  startedAt: string;
  endedAt: string | null;
  durationSeconds: number;
  state: MachineState;
  reportedCode: StopCode;
  confirmedCode: StopCode | null;
  reason: StopCode;
  needsReason: boolean;
}

export interface SectionDowntime {
  sectionCode: string;
  sectionName: string;
  events: DowntimeEvent[];
}
