import { AttendanceRecord } from './attendance.service';

const headers = [
  'Empleado',
  'Obra / centro',
  'Entrada',
  'Salida',
  'Pausa total',
  'Tiempo efectivo',
  'Estado',
];

export function buildAttendanceCsv(records: AttendanceRecord[], now = new Date()): string {
  const rows = records.map((record) => {
    const end = record.clockOut ? new Date(record.clockOut) : now;
    const activeBreakSeconds = record.breakStartedAt && !record.clockOut
      ? Math.max(0, (end.getTime() - Date.parse(record.breakStartedAt)) / 1000)
      : 0;
    const breakSeconds = record.breakDurationSeconds + activeBreakSeconds;
    const workedSeconds = Math.max(
      0,
      Math.floor((end.getTime() - Date.parse(record.clockIn)) / 1000 - breakSeconds),
    );

    return [
      spreadsheetSafe(record.employeeName),
      spreadsheetSafe(record.siteName || 'Sin obra'),
      formatDateTime(record.clockIn),
      formatDateTime(record.clockOut),
      formatDuration(breakSeconds),
      formatDuration(workedSeconds),
      record.clockOut ? 'Completada' : record.breakStartedAt ? 'En pausa' : 'En curso',
    ];
  });

  return '\uFEFF' + [headers, ...rows].map((row) => row.map(escapeCell).join(';')).join('\r\n');
}

export function attendanceCsvFilename(employeeName: string, date = new Date()): string {
  const employee = employeeName
    .normalize('NFKD')
    .replace(/[\u0300-\u036f]/g, '')
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-|-$/g, '') || 'empleado';
  const day = date.toISOString().slice(0, 10);
  return `fichajes-${employee}-${day}.csv`;
}

function formatDateTime(value: string | null): string {
  return value ? new Date(value).toLocaleString('es-ES', { dateStyle: 'short', timeStyle: 'short' }) : '';
}

function formatDuration(seconds: number): string {
  const totalMinutes = Math.floor(seconds / 60);
  const hours = Math.floor(totalMinutes / 60).toString().padStart(2, '0');
  const minutes = (totalMinutes % 60).toString().padStart(2, '0');
  return `${hours}:${minutes}`;
}

function spreadsheetSafe(value: string): string {
  return /^[=+\-@\t\r]/.test(value) ? `'${value}` : value;
}

function escapeCell(value: string): string {
  return `"${value.replace(/"/g, '""')}"`;
}
