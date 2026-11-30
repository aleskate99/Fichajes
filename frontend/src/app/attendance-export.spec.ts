import { describe, expect, it } from 'vitest';
import { attendanceCsvFilename, buildAttendanceCsv } from './attendance-export';
import { AttendanceRecord } from './attendance.service';

describe('attendance CSV export', () => {
  const record: AttendanceRecord = {
    id: 'record-1',
    employeeId: 'user-1',
    employeeName: 'Ana García; Obras',
    siteName: 'Reforma nave',
    clockIn: '2026-11-30T08:00:00.000Z',
    clockOut: '2026-11-30T17:00:00.000Z',
    breakStartedAt: null,
    breakDurationSeconds: 3600,
  };

  it('exports quoted columns with effective time excluding breaks', () => {
    const csv = buildAttendanceCsv([record]);

    expect(csv.startsWith('\uFEFF"Empleado";"Obra / centro";"Entrada"')).toBe(true);
    expect(csv).toContain('"Ana García; Obras"');
    expect(csv).toContain('"Reforma nave"');
    expect(csv).toContain('"01:00";"08:00";"Completada"');
  });

  it('marks spreadsheet formulas as text and creates a safe filename', () => {
    const riskyRecord = { ...record, employeeName: '=1+1' };

    expect(buildAttendanceCsv([riskyRecord])).toContain("\"'=1+1\"");
    expect(attendanceCsvFilename('Álex O’Connor', new Date('2026-11-30T12:00:00.000Z')))
      .toBe('fichajes-alex-o-connor-2026-11-30.csv');
  });
});
