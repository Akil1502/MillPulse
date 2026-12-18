// Test data shared by several specs. Not a spec itself, so importing it does not run any tests twice.
import { Alert, Me, Permission, Role } from '../core/models';

/** An open warning about RA-02's motor, raised at 09:00 UTC. */
export function alert(id: number, overrides: Partial<Alert> = {}): Alert {
  return {
    id,
    rule: 'motorTemperature',
    severity: 'warning',
    sectionCode: 'RA',
    sectionName: 'Ring Spinning A',
    machineId: 2,
    machineCode: 'RA-02',
    message: 'Motor at 57.0 °C, 12.0 °C above normal.',
    value: 57,
    limit: 55,
    raisedAt: '2026-12-17T09:00:00Z',
    updatedAt: '2026-12-17T09:00:00Z',
    acknowledgedAt: null,
    acknowledgedBy: null,
    escalatedAt: null,
    escalatedBy: null,
    autoEscalated: false,
    resolvedAt: null,
    workOrderId: null,
    workOrderStatus: null,
    ...overrides,
  };
}

/** What each role may do, as the API sends it (MillPulse.Core.Users.Permissions). */
const PERMISSIONS: Record<Role, Permission[]> = {
  operator: ['confirmStops', 'handleAlerts'],
  maintenance: ['handleAlerts', 'doMaintenance'],
  supervisor: ['confirmStops', 'handleAlerts', 'doMaintenance', 'runScenarios', 'viewAudit'],
  manager: ['confirmStops', 'handleAlerts', 'doMaintenance', 'runScenarios', 'viewAudit', 'manageUsers', 'viewDiagnostics'],
};

const NAMES: Record<Role, string> = { operator: 'Kavitha', maintenance: 'Murugan', supervisor: 'Senthil', manager: 'Lakshmi' };

/** A signed-in demo user of a role. */
export function me(role: Role, overrides: Partial<Me> = {}): Me {
  return {
    id: ['operator', 'maintenance', 'supervisor', 'manager'].indexOf(role) + 1,
    userName: `demo-${role}`,
    displayName: NAMES[role],
    role,
    isDemo: true,
    permissions: PERMISSIONS[role],
    publicDemo: false,
    ...overrides,
  };
}
