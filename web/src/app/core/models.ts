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
  /** Open alerts: sent with the snapshot only; afterwards they arrive with AlertsChanged. */
  alerts?: Alert[];
  /** The API instance this browser is connected to: sent with the snapshot only. */
  servedBy?: string;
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
  /** Who confirmed the reason, when someone did. */
  confirmedBy: string | null;
}

export interface SectionDowntime {
  sectionCode: string;
  sectionName: string;
  events: DowntimeEvent[];
}

// Alerts and maintenance

export type AlertRule = 'endBreaks' | 'humidity' | 'motorTemperature' | 'repeatedStops';
export type AlertSeverity = 'warning' | 'critical';
export type WorkOrderStatus = 'open' | 'inProgress' | 'done';
export type WorkOrderPriority = 'normal' | 'urgent';

export const ALERT_TITLES: Record<AlertRule, string> = {
  motorTemperature: 'Motor running hot',
  repeatedStops: 'Repeated breakdowns',
  humidity: 'Humidity out of range',
  endBreaks: 'End breaks high',
};

export const SEVERITY_LABELS: Record<AlertSeverity, string> = {
  warning: 'Warning',
  critical: 'Critical',
};

export const WORK_ORDER_STATUS_LABELS: Record<WorkOrderStatus, string> = {
  open: 'Open',
  inProgress: 'In progress',
  done: 'Done',
};

export interface Alert {
  id: number;
  rule: AlertRule;
  /** The highest severity reached while open. */
  severity: AlertSeverity;
  sectionCode: string;
  sectionName: string;
  /** Empty for section alerts such as humidity. */
  machineId: number | null;
  machineCode: string | null;
  message: string;
  value: number;
  limit: number;
  raisedAt: string;
  updatedAt: string;
  acknowledgedAt: string | null;
  acknowledgedBy: string | null;
  escalatedAt: string | null;
  escalatedBy: string | null;
  /** Escalated because nobody acknowledged it in time. */
  autoEscalated: boolean;
  resolvedAt: string | null;
  workOrderId: number | null;
  workOrderStatus: WorkOrderStatus | null;
}

export interface WorkOrder {
  id: number;
  title: string;
  description: string | null;
  notes: string | null;
  priority: WorkOrderPriority;
  status: WorkOrderStatus;
  sectionCode: string;
  machineId: number | null;
  machineCode: string | null;
  alertId: number | null;
  alertRule: AlertRule | null;
  createdAt: string;
  createdBy: string | null;
  startedAt: string | null;
  startedBy: string | null;
  completedAt: string | null;
  completedBy: string | null;
}

export interface NewWorkOrder {
  title: string;
  description?: string;
  machineId?: number;
  sectionCode?: string;
  priority: WorkOrderPriority;
}

export interface MachineReliability {
  id: number;
  code: string;
  sectionCode: string;
  failures: number;
  runHours: number;
  repairHours: number;
  /** Running hours per failure; null with no failures. */
  mtbfHours: number | null;
  /** Average repair time of the failures that ended; null with none. */
  mttrMinutes: number | null;
  openWorkOrders: number;
}

export interface ReliabilityReport {
  days: number;
  from: string;
  failures: number;
  runHours: number;
  mtbfHours: number | null;
  mttrMinutes: number | null;
  alertsRaised: number;
  meanMinutesToAcknowledge: number | null;
  openWorkOrders: number;
  machines: MachineReliability[];
}

// Replay of a past shift

export interface ReplayMachine {
  id: number;
  /** Per minute of the shift: output as thousandths of rated output; null when the machine sent nothing. */
  efficiency: (number | null)[];
  /** Per minute: breaks counted. */
  breaks: number[];
  /** Per minute: the hottest motor reading. */
  temperatureC: (number | null)[];
}

export interface ReplaySection {
  code: string;
  /** Per minute: average room humidity. */
  humidityPct: (number | null)[];
}

export interface ReplayStop {
  machineId: number;
  /** Seconds from the start of the shift. */
  start: number;
  /** Null when the stop was still going at the end of the replay. */
  end: number | null;
  state: MachineState;
  code: StopCode;
}

export interface ReplayData {
  date: string;
  shift: string;
  start: string;
  end: string;
  dataUntil: string;
  /** Minutes that can be replayed. */
  minutes: number;
  inProgress: boolean;
  hasData: boolean;
  machines: ReplayMachine[];
  sections: ReplaySection[];
  stops: ReplayStop[];
  alerts: Alert[];
}

// Users, roles and the audit trail

export type Role = 'operator' | 'maintenance' | 'supervisor' | 'manager';

export type Permission =
  | 'confirmStops'
  | 'handleAlerts'
  | 'doMaintenance'
  | 'runScenarios'
  | 'viewAudit'
  | 'manageUsers'
  | 'viewDiagnostics';

export const ROLES: Role[] = ['operator', 'maintenance', 'supervisor', 'manager'];

export const ROLE_LABELS: Record<Role, string> = {
  operator: 'Operator',
  maintenance: 'Maintenance',
  supervisor: 'Supervisor',
  manager: 'Manager',
};

/** The signed-in user, with what the API lets them do. */
export interface Me {
  id: number;
  userName: string;
  displayName: string;
  role: Role;
  isDemo: boolean;
  permissions: Permission[];
  /** A demo session on the public demo: it cannot change accounts or write text other visitors would see. */
  publicDemo: boolean;
}

export interface AuthConfig {
  demo: boolean;
  demoAccounts: { role: Role; displayName: string }[];
}

export interface UserAccount {
  id: number;
  userName: string;
  displayName: string;
  role: Role;
  isActive: boolean;
  isDemo: boolean;
  createdAt: string;
  lastSignInAt: string | null;
}

export interface NewUser {
  userName: string;
  displayName: string;
  role: Role;
  password: string;
}

export type AuditAction =
  | 'signedIn'
  | 'signInFailed'
  | 'signedOut'
  | 'scenarioRun'
  | 'stopReasonConfirmed'
  | 'alertAcknowledged'
  | 'alertEscalated'
  | 'alertAutoEscalated'
  | 'workOrderCreated'
  | 'workOrderStarted'
  | 'workOrderCompleted'
  | 'userCreated'
  | 'userRoleChanged'
  | 'userDeactivated'
  | 'userReactivated';

export const AUDIT_LABELS: Record<AuditAction, string> = {
  signedIn: 'Signed in',
  signInFailed: 'Sign-in refused',
  signedOut: 'Signed out',
  scenarioRun: 'Ran a demo scenario',
  stopReasonConfirmed: 'Confirmed a stop reason',
  alertAcknowledged: 'Acknowledged an alert',
  alertEscalated: 'Escalated an alert',
  alertAutoEscalated: 'Alert escalated by itself',
  workOrderCreated: 'Raised a work order',
  workOrderStarted: 'Started a work order',
  workOrderCompleted: 'Completed a work order',
  userCreated: 'Created an account',
  userRoleChanged: 'Changed a role',
  userDeactivated: 'Deactivated an account',
  userReactivated: 'Reactivated an account',
};

export interface AuditEntry {
  id: number;
  at: string;
  userId: number | null;
  /** Empty when the system acted by itself. */
  by: string | null;
  action: AuditAction;
  target: string | null;
  details: string | null;
}

export interface AuditPage {
  entries: AuditEntry[];
  /** Pass as before= for the next, older page; null at the end. */
  before: number | null;
}
