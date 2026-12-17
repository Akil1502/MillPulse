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
