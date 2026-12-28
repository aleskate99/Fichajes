import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { interval, Observable } from 'rxjs';
import { attendanceCsvFilename, buildAttendanceCsv } from './attendance-export';
import { AttendanceRecord, AttendanceService, Worksite } from './attendance.service';
import { AuthService } from './auth.service';

@Component({
  imports: [DatePipe, FormsModule, RouterLink],
  selector: 'app-attendance',
  templateUrl: './attendance.component.html',
  styleUrl: './attendance.component.css',
})
export class AttendanceComponent {
  private readonly attendance = inject(AttendanceService);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  readonly employeeName = computed(() => this.auth.user()?.name ?? 'equipo');
  readonly employeeInitials = computed(() => {
    const words = this.employeeName().trim().split(/\s+/).filter(Boolean);
    return words.length > 1
      ? `${words[0][0]}${words[words.length - 1][0]}`.toLocaleUpperCase('es')
      : (words[0]?.slice(0, 2) ?? 'E').toLocaleUpperCase('es');
  });
  readonly profilePhoto = signal<string | null>(this.readProfilePhoto());
  readonly profilePhotoError = signal('');
  readonly worksites = signal<Worksite[]>([]);
  readonly selectedWorksiteId = signal<number | null>(Number(sessionStorage.getItem('fichappjes.worksiteId')) || null);
  readonly records = signal<AttendanceRecord[]>([]);
  readonly historyFrom = signal('');
  readonly historyTo = signal('');
  readonly showAllHistory = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly passwordFormOpen = signal(false);
  readonly passwordBusy = signal(false);
  readonly passwordError = signal('');
  readonly passwordNotice = signal('');
  readonly now = signal(Date.now());
  readonly activeRecord = computed(() => this.records().find((record) => !record.clockOut) ?? null);
  readonly isOnBreak = computed(() => !!this.activeRecord()?.breakStartedAt);
  readonly todayRecords = computed(() => {
    const today = new Date(this.now()).toDateString();
    return this.records().filter((record) => new Date(record.clockIn).toDateString() === today);
  });
  readonly filteredHistory = computed(() => {
    const from = this.historyFrom();
    const to = this.historyTo();
    if (from && to && from > to) return [];
    return this.records().filter((record) => {
      const date = this.localDateKey(new Date(record.clockIn));
      return (!from || date >= from) && (!to || date <= to);
    });
  });
  readonly historyWorkedSeconds = computed(() =>
    this.filteredHistory().reduce((total, record) => total + this.calculateWorkedSeconds(record), 0),
  );
  readonly visibleHistory = computed(() => {
    const filtered = this.filteredHistory();
    return this.showAllHistory() || this.historyFrom() || this.historyTo() ? filtered : filtered.slice(0, 5);
  });
  readonly workedSeconds = computed(() => {
    const record = this.activeRecord();
    return record ? this.calculateWorkedSeconds(record) : 0;
  });
  readonly todayWorkedSeconds = computed(() =>
    this.todayRecords().reduce((total, record) => total + this.calculateWorkedSeconds(record), 0),
  );
  readonly weeklyRecords = computed(() => {
    const now = new Date(this.now());
    const weekStart = new Date(now.getFullYear(), now.getMonth(), now.getDate());
    weekStart.setDate(weekStart.getDate() - ((weekStart.getDay() + 6) % 7));
    const weekEnd = new Date(weekStart);
    weekEnd.setDate(weekEnd.getDate() + 7);
    return this.records()
      .filter((record) => {
        const clockIn = Date.parse(record.clockIn);
        return clockIn >= weekStart.getTime() && clockIn < weekEnd.getTime();
      });
  });
  readonly weekWorkedSeconds = computed(() =>
    this.weeklyRecords().reduce((total, record) => total + this.calculateWorkedSeconds(record), 0),
  );
  readonly weekBreakSeconds = computed(() =>
    this.weeklyRecords().reduce((total, record) => {
      const activeBreak = record.breakStartedAt
        ? Math.max(0, (this.now() - Date.parse(record.breakStartedAt)) / 1000)
        : 0;
      return total + record.breakDurationSeconds + activeBreak;
    }, 0),
  );
  readonly weekWorkDays = computed(() => new Set(
    this.weeklyRecords().map((record) => new Date(record.clockIn).toDateString()),
  ).size);
  readonly weekAverageSeconds = computed(() =>
    this.weekWorkDays() ? Math.floor(this.weekWorkedSeconds() / this.weekWorkDays()) : 0,
  );
  readonly todayBreakSeconds = computed(() =>
    this.todayRecords().reduce((total, record) => {
      const activeBreak = record.breakStartedAt
        ? Math.max(0, (this.now() - Date.parse(record.breakStartedAt)) / 1000)
        : 0;
      return total + record.breakDurationSeconds + activeBreak;
    }, 0),
  );
  readonly isAdmin = computed(() => this.auth.hasRole('Admin'));

  constructor() {
    interval(1000).pipe(takeUntilDestroyed()).subscribe(() => this.now.set(Date.now()));
    this.loadWorksites();
    this.loadRecords();
  }

  loadWorksites(): void {
    this.attendance.getWorksites().subscribe({
      next: (worksites) => {
        this.worksites.set(worksites);
        const selected = this.selectedWorksiteId();
        if (!selected || !worksites.some((worksite) => worksite.id === selected))
          this.selectWorksite(worksites[0]?.id ?? null);
      },
      error: (error: HttpErrorResponse) => this.showError(error),
    });
  }

  selectWorksite(value: string | number | null): void {
    const id = typeof value === 'string' ? Number(value) || null : value;
    this.selectedWorksiteId.set(id);
    if (id) sessionStorage.setItem('fichappjes.worksiteId', String(id));
    else sessionStorage.removeItem('fichappjes.worksiteId');
  }

  async saveProfilePhoto(input: HTMLInputElement): Promise<void> {
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    this.profilePhotoError.set('');
    if (!['image/jpeg', 'image/png', 'image/webp'].includes(file.type)) {
      this.profilePhotoError.set('Elige una imagen JPG, PNG o WebP.');
      return;
    }
    if (file.size > 10 * 1024 * 1024) {
      this.profilePhotoError.set('La imagen debe pesar menos de 10 MB.');
      return;
    }

    let bitmap: ImageBitmap | undefined;
    try {
      bitmap = await createImageBitmap(file);
      if (bitmap.width * bitmap.height > 40_000_000) {
        this.profilePhotoError.set('La imagen tiene demasiada resolución. Elige otra más pequeña.');
        return;
      }
      const size = 256;
      const cropSize = Math.min(bitmap.width, bitmap.height);
      const canvas = document.createElement('canvas');
      canvas.width = size;
      canvas.height = size;
      const context = canvas.getContext('2d');
      if (!context) throw new Error('Canvas no disponible');
      context.fillStyle = '#fff';
      context.fillRect(0, 0, size, size);
      context.drawImage(
        bitmap,
        (bitmap.width - cropSize) / 2,
        (bitmap.height - cropSize) / 2,
        cropSize,
        cropSize,
        0,
        0,
        size,
        size,
      );
      const photo = canvas.toDataURL('image/jpeg', 0.84);
      const key = this.profilePhotoStorageKey();
      if (!key) return;
      localStorage.setItem(key, photo);
      this.profilePhoto.set(photo);
    } catch {
      this.profilePhotoError.set('No se pudo guardar la foto. Prueba con otra imagen.');
    } finally {
      bitmap?.close();
    }
  }

  loadRecords(): void {
    this.attendance.getRecords().subscribe({
      next: (records) => this.records.set(records),
      error: (error: HttpErrorResponse) => this.showError(error),
    });
  }

  clockIn(): void {
    const worksiteId = this.selectedWorksiteId();
    if (worksiteId) this.submit(() => this.attendance.clockIn(worksiteId));
  }

  clockOut(): void {
    this.submit(() => this.attendance.clockOut());
  }

  toggleBreak(): void {
    const action = this.isOnBreak()
      ? () => this.attendance.endBreak()
      : () => this.attendance.startBreak();
    this.submit(action);
  }

  formatDuration(seconds: number): string {
    const hours = Math.floor(seconds / 3600).toString().padStart(2, '0');
    const minutes = Math.floor((seconds % 3600) / 60).toString().padStart(2, '0');
    return `${hours}:${minutes}`;
  }

  exportHistory(): void {
    const now = new Date(this.now());
    const blob = new Blob([buildAttendanceCsv(this.filteredHistory(), now)], { type: 'text/csv;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = attendanceCsvFilename(this.employeeName(), now);
    link.click();
    setTimeout(() => URL.revokeObjectURL(url), 0);
  }

  setHistoryFrom(value: string): void {
    this.historyFrom.set(value);
  }

  setHistoryTo(value: string): void {
    this.historyTo.set(value);
  }

  clearHistoryFilters(): void {
    this.historyFrom.set('');
    this.historyTo.set('');
    this.showAllHistory.set(false);
  }

  private localDateKey(date: Date): string {
    const year = date.getFullYear();
    const month = String(date.getMonth() + 1).padStart(2, '0');
    const day = String(date.getDate()).padStart(2, '0');
    return `${year}-${month}-${day}`;
  }

  private profilePhotoStorageKey(): string | null {
    const userId = this.auth.user()?.id;
    return userId ? `fichappjes.profilePhoto:${userId}` : null;
  }

  private readProfilePhoto(): string | null {
    const key = this.profilePhotoStorageKey();
    if (!key) return null;
    try {
      const photo = localStorage.getItem(key);
      return photo?.startsWith('data:image/jpeg;base64,') ? photo : null;
    } catch {
      return null;
    }
  }

  logout(): void {
    this.auth.logout();
    void this.router.navigateByUrl('/login');
  }

  openPasswordForm(): void {
    this.passwordError.set('');
    this.passwordNotice.set('');
    this.passwordFormOpen.set(true);
  }

  closePasswordForm(): void {
    if (this.passwordBusy()) return;
    this.passwordFormOpen.set(false);
    this.passwordError.set('');
  }

  changePassword(currentPassword: string, newPassword: string): void {
    if (this.passwordBusy()) return;
    this.passwordBusy.set(true);
    this.passwordError.set('');
    this.passwordNotice.set('');
    this.auth.changePassword(currentPassword, newPassword).subscribe({
      next: () => {
        this.passwordBusy.set(false);
        this.passwordFormOpen.set(false);
        this.passwordNotice.set('Contraseña cambiada correctamente.');
      },
      error: (error: HttpErrorResponse) => {
        this.passwordBusy.set(false);
        if (error.status === 401) {
          this.logout();
          return;
        }
        this.passwordError.set(error.error?.message ?? 'No se pudo cambiar la contraseña.');
      },
    });
  }

  private calculateWorkedSeconds(record: AttendanceRecord): number {
    const end = record.clockOut ? Date.parse(record.clockOut) : this.now();
    const activeBreakSeconds = record.breakStartedAt
      ? Math.max(0, (end - Date.parse(record.breakStartedAt)) / 1000)
      : 0;
    return Math.max(
      0,
      Math.floor((end - Date.parse(record.clockIn)) / 1000 - record.breakDurationSeconds - activeBreakSeconds),
    );
  }

  private submit(action: () => Observable<AttendanceRecord>): void {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    action().subscribe({
      next: (record) => {
        this.records.update((records) => [record, ...records.filter((item) => item.id !== record.id)]);
        this.busy.set(false);
      },
      error: (error: HttpErrorResponse) => {
        this.showError(error);
        this.busy.set(false);
      },
    });
  }

  private showError(error: HttpErrorResponse): void {
    if (error.status === 401) {
      this.auth.logout();
      void this.router.navigateByUrl('/login');
      return;
    }
    this.error.set(error.error?.message ?? 'No se pudo conectar con el servicio. Comprueba que la API esté iniciada.');
  }
}
