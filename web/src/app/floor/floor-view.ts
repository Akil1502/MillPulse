import { Alert, FloorLayout, MachineLayout, MachineSnapshot, SectionLayout } from '../core/models';

// What the floor map draws, built the same way from the live feed and from a replay.

export interface TileView {
  layout: MachineLayout;
  live: MachineSnapshot | undefined;
  /** The machine's most severe open alert. */
  alert: Alert | undefined;
}

export interface SectionView {
  layout: SectionLayout;
  /** Position in the process, 1 = blow room. */
  step: number;
  tiles: TileView[];
  running: number;
  idle: number;
  stopped: number;
  offline: number;
  efficiency: number | null;
  /** Open alerts about the whole section, such as humidity. */
  alerts: Alert[];
}

export interface SelectedMachine {
  machine: MachineLayout;
  section: SectionLayout;
  live: MachineSnapshot | undefined;
}

export type MachineIndex = ReadonlyMap<number, { machine: MachineLayout; section: SectionLayout }>;

export function indexMachines(layout: FloorLayout | null): MachineIndex {
  const index = new Map<number, { machine: MachineLayout; section: SectionLayout }>();
  for (const section of layout?.sections ?? []) {
    for (const machine of section.machines) {
      index.set(machine.id, { machine, section });
    }
  }
  return index;
}

/** Most urgent first: critical before warning, unacknowledged before acknowledged, newest first. */
export function sortAlerts(alerts: readonly Alert[]): Alert[] {
  return [...alerts].sort((a, b) => rank(a) - rank(b) || Date.parse(b.raisedAt) - Date.parse(a.raisedAt));
}

/** Each machine's alerts, most urgent first. Expects alerts already sorted. */
export function alertsByMachine(sorted: readonly Alert[]): ReadonlyMap<number, Alert[]> {
  const byMachine = new Map<number, Alert[]>();
  for (const alert of sorted) {
    if (alert.machineId !== null) {
      byMachine.set(alert.machineId, [...(byMachine.get(alert.machineId) ?? []), alert]);
    }
  }
  return byMachine;
}

/** Sections in process order with their tiles, state counts, average efficiency and section alerts. */
export function buildSections(
  layout: FloorLayout | null,
  machines: ReadonlyMap<number, MachineSnapshot>,
  sortedAlerts: readonly Alert[],
): SectionView[] {
  const byMachine = alertsByMachine(sortedAlerts);
  return (layout?.sections ?? []).map((section, i) => {
    const view: SectionView = {
      layout: section,
      step: i + 1,
      tiles: section.machines.map((machine) => ({
        layout: machine,
        live: machines.get(machine.id),
        alert: byMachine.get(machine.id)?.[0],
      })),
      running: 0,
      idle: 0,
      stopped: 0,
      offline: 0,
      efficiency: null,
      alerts: sortedAlerts.filter((a) => a.machineId === null && a.sectionCode === section.code),
    };
    let efficiencySum = 0;
    for (const tile of view.tiles) {
      const state = tile.live?.state ?? 'offline';
      view[state]++;
      if (state !== 'offline') {
        efficiencySum += tile.live!.efficiency;
      }
    }
    const reporting = view.tiles.length - view.offline;
    view.efficiency = reporting > 0 ? efficiencySum / reporting : null;
    return view;
  });
}

function rank(alert: Alert): number {
  return (alert.severity === 'critical' ? 0 : 2) + (alert.acknowledgedAt ? 1 : 0);
}
