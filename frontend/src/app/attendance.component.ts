import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { interval, Observable } from 'rxjs';
import { attendanceCsvFilename, buildAttendanceCsv } from './attendance-export';
import { AttendanceChangeRequest, AttendanceRecord, AttendanceService, Worksite } from './attendance.service';
import { AuthService } from './auth.service';

interface CalendarDay {
  key: string;
  date: Date;
  dayNumber: number;
  inMonth: boolean;
  records: AttendanceRecord[];
  workedSeconds: number;
}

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
  private readonly destroyRef = inject(DestroyRef);
  private dialogReturnFocus: HTMLElement | null = null;
  readonly employeeName = computed(() => this.auth.user()?.name ?? 'equipo');
  readonly employeeInitials = computed(() => {
    const words = this.employeeName().trim().split(/\s+/).filter(Boolean);
    return words.length > 1
      ? `${words[0][0]}${words[words.length - 1][0]}`.toLocaleUpperCase('es')
      : (words[0]?.slice(0, 2) ?? 'E').toLocaleUpperCase('es');
  });
  readonly profilePhoto = signal<string | null>(this.readProfilePhoto());
  readonly profilePhotoError = signal('');
  readonly profilePhotoNotice = signal('');
  readonly profilePhotoBusy = signal(false);
  readonly worksites = signal<Worksite[]>([]);
  readonly selectedWorksiteId = signal<number | null>(Number(sessionStorage.getItem('fichappjes.worksiteId')) || null);
  readonly records = signal<AttendanceRecord[]>([]);
  readonly changeRequests = signal<AttendanceChangeRequest[]>([]);
  readonly changeRequestsLoaded = signal(false);
  readonly changeRequestBusy = signal(false);
  readonly changeRequestError = signal('');
  readonly changeRequestNotice = signal('');
  readonly incidentClockIn = signal(this.currentLocalDateTime());
  readonly incidentClockOut = signal(this.currentLocalDateTime());
  readonly incidentWorksiteId = signal<number | null>(null);
  readonly incidentAttendanceRecordId = signal('');
  readonly incidentReason = signal('');
  readonly calendarMonth = signal(new Date(new Date().getFullYear(), new Date().getMonth(), 1));
  readonly selectedCalendarDay = signal(this.localDateKey(new Date()));
  readonly calendarMonthLabel = computed(() => new Intl.DateTimeFormat('es-ES', {
    month: 'long', year: 'numeric',
  }).format(this.calendarMonth()));
  readonly calendarCells = computed<CalendarDay[]>(() => {
    const month = this.calendarMonth();
    const first = new Date(month.getFullYear(), month.getMonth(), 1);
    const start = new Date(first);
    start.setDate(first.getDate() - ((first.getDay() + 6) % 7));
    return Array.from({ length: 42 }, (_, index) => {
      const date = new Date(start);
      date.setDate(start.getDate() + index);
      const key = this.localDateKey(date);
      const records = this.records().filter((record) => this.localDateKey(new Date(record.clockIn)) === key);
      return {
        key,
        date,
        dayNumber: date.getDate(),
        inMonth: date.getMonth() === month.getMonth(),
        records,
        workedSeconds: records.reduce((total, record) => total + this.calculateWorkedSeconds(record), 0),
      };
    });
  });
  readonly selectedDayRecords = computed(() => this.records()
    .filter((record) => this.localDateKey(new Date(record.clockIn)) === this.selectedCalendarDay())
    .sort((a, b) => Date.parse(a.clockIn) - Date.parse(b.clockIn)));
  readonly selectedCalendarDayLabel = computed(() => {
    const [year, month, day] = this.selectedCalendarDay().split('-').map(Number);
    return new Intl.DateTimeFormat('es-ES', {
      weekday: 'long', day: 'numeric', month: 'long',
    }).format(new Date(year, month - 1, day));
  });
  readonly incidentDateRecords = computed(() => {
    const clockIn = this.incidentClockIn();
    if (!clockIn) return [];
    const dateKey = clockIn.slice(0, 10);
    return this.records().filter((record) =>
      this.localDateKey(new Date(record.clockIn)) === dateKey && !!record.clockOut,
    );
  });
  readonly historyFrom = signal('');
  readonly historyTo = signal('');
  readonly showAllHistory = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly connectionIssue = signal(false);
  readonly passwordFormOpen = signal(false);
  readonly passwordBusy = signal(false);
  readonly passwordError = signal('');
  readonly passwordNotice = signal('');
  readonly profileFormOpen = signal(false);
  readonly profileBusy = signal(false);
  readonly profileError = signal('');
  readonly profileName = signal('');
  readonly profileEmail = signal('');
  readonly now = signal(Date.now());
  readonly todayDateKey = computed(() => this.localDateKey(new Date(this.now())));
  readonly maxDateTime = computed(() => this.toLocalDateTimeInput(new Date(this.now()).toISOString()));
  readonly canAdvanceCalendarMonth = computed(() => {
    const displayedMonth = this.calendarMonth();
    const today = new Date(this.now());
    return displayedMonth.getFullYear() < today.getFullYear()
      || (displayedMonth.getFullYear() === today.getFullYear() && displayedMonth.getMonth() < today.getMonth());
  });
  readonly activeNavSection = signal('jornada');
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
  readonly pendingChangeRequestCount = computed(() =>
    this.changeRequests().filter((request) => request.status === 'Pendiente').length,
  );
  readonly reviewedChangeRequests = computed(() => this.changeRequests()
    .filter((request) => request.status !== 'Pendiente')
    .slice(0, 3));
  readonly notificationCount = computed(() =>
    (this.staleOpenRecord() ? 1 : 0) + this.pendingChangeRequestCount() + this.reviewedChangeRequests().length,
  );
  readonly staleOpenRecord = computed(() => {
    const record = this.activeRecord();
    return record && this.now() - Date.parse(record.clockIn) >= 12 * 60 * 60 * 1000 ? record : null;
  });

  constructor() {
    interval(1000).pipe(takeUntilDestroyed()).subscribe(() => this.now.set(Date.now()));
    this.loadWorksites();
    this.loadRecords();
    this.loadChangeRequests();
    this.loadProfilePhoto();
    queueMicrotask(() => this.observeMobileSections());
  }

  scrollToTop(): void {
    const reduceMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    window.scrollTo({ top: 0, behavior: reduceMotion ? 'auto' : 'smooth' });
  }

  positionAccountMenu(menu: HTMLDetailsElement): void {
    if (!menu.open || window.matchMedia('(min-width: 601px)').matches) return;
    const trigger = menu.querySelector('summary');
    const panel = menu.querySelector<HTMLElement>('.account-menu-panel');
    if (!trigger || !panel) return;
    const panelHeight = Math.min(panel.scrollHeight, window.innerHeight - 24);
    const maxTop = window.innerHeight - panelHeight - 12;
    const top = Math.min(trigger.getBoundingClientRect().bottom + 8, maxTop);
    menu.style.setProperty('--account-menu-top', `${Math.max(12, top)}px`);
  }

  trapDialogFocus(event: KeyboardEvent, dialog: HTMLElement): void {
    if (event.key !== 'Tab') return;
    const controls = Array.from(dialog.querySelectorAll<HTMLElement>(
      'a[href], button:not(:disabled), input:not(:disabled), select:not(:disabled), textarea:not(:disabled), [tabindex]:not([tabindex="-1"])',
    )).filter((control) => control.getClientRects().length > 0);
    if (!controls.length) {
      event.preventDefault();
      dialog.focus();
      return;
    }
    const first = controls[0];
    const last = controls[controls.length - 1];
    if (event.shiftKey && (document.activeElement === first || document.activeElement === dialog)) {
      event.preventDefault();
      last.focus();
    } else if (!event.shiftKey && (document.activeElement === last || document.activeElement === dialog)) {
      event.preventDefault();
      first.focus();
    }
  }

  private observeMobileSections(): void {
    if (typeof IntersectionObserver === 'undefined') return;
    const sections = ['jornada', 'calendario', 'historial']
      .map((id) => document.getElementById(id))
      .filter((element): element is HTMLElement => !!element);
    const observer = new IntersectionObserver((entries) => {
      const visible = entries.filter((entry) => entry.isIntersecting)
        .sort((a, b) => a.boundingClientRect.top - b.boundingClientRect.top)[0];
      if (visible) this.activeNavSection.set(visible.target.id);
    }, { rootMargin: '-15% 0px -68% 0px', threshold: 0 });
    sections.forEach((section) => observer.observe(section));
    this.destroyRef.onDestroy(() => observer.disconnect());
  }

  private rememberDialogFocus(): void {
    const active = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    this.dialogReturnFocus = active?.closest('.account-menu-panel')
      ? active.closest('details')?.querySelector('summary') ?? active
      : active;
  }

  private focusDialog(dialogId: string): void {
    setTimeout(() => {
      const dialogIsOpen = dialogId === 'profile-dialog' ? this.profileFormOpen() : this.passwordFormOpen();
      if (dialogIsOpen) document.getElementById(dialogId)?.focus();
    });
  }

  private restoreDialogFocus(): void {
    const returnFocus = this.dialogReturnFocus;
    this.dialogReturnFocus = null;
    setTimeout(() => {
      if (returnFocus?.isConnected) returnFocus.focus();
      else document.querySelector<HTMLElement>('.account-trigger')?.focus();
    });
  }

  loadWorksites(): void {
    this.attendance.getWorksites().subscribe({
      next: (worksites) => {
        this.worksites.set(worksites);
        if (!this.incidentWorksiteId()) this.incidentWorksiteId.set(worksites[0]?.id ?? null);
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
    this.profilePhotoNotice.set('');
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
      let photo = '';
      for (const quality of [0.84, 0.72, 0.6, 0.48]) {
        photo = canvas.toDataURL('image/jpeg', quality);
        const base64 = photo.slice(photo.indexOf(',') + 1);
        if (base64.length * 0.75 <= 65_536) break;
      }
      this.profilePhotoBusy.set(true);
      this.auth.updateProfilePhoto(photo).subscribe({
        next: (result) => {
          this.profilePhoto.set(result.profilePhoto);
          this.cacheProfilePhoto(result.profilePhoto);
          this.profilePhotoBusy.set(false);
          this.profilePhotoNotice.set('Foto de perfil guardada en tu cuenta.');
        },
        error: (error: HttpErrorResponse) => {
          this.profilePhotoBusy.set(false);
          this.profilePhotoError.set(error.error?.message ?? 'No se pudo guardar la foto. Comprueba la conexión e inténtalo de nuevo.');
        },
      });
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

  loadChangeRequests(): void {
    this.attendance.getChangeRequests().subscribe({
      next: (requests) => { this.changeRequests.set(requests); this.changeRequestsLoaded.set(true); },
      error: (error: HttpErrorResponse) => { this.showError(error); this.changeRequestsLoaded.set(true); },
    });
  }

  moveCalendarMonth(amount: number): void {
    if (amount > 0 && !this.canAdvanceCalendarMonth()) return;
    const current = this.calendarMonth();
    this.calendarMonth.set(new Date(current.getFullYear(), current.getMonth() + amount, 1));
  }

  selectCalendarDay(day: CalendarDay): void {
    if (day.key > this.todayDateKey()) return;
    this.selectedCalendarDay.set(day.key);
    if (!day.inMonth) this.calendarMonth.set(new Date(day.date.getFullYear(), day.date.getMonth(), 1));
  }

  selectTodayInCalendar(): void {
    const today = new Date();
    this.calendarMonth.set(new Date(today.getFullYear(), today.getMonth(), 1));
    this.selectedCalendarDay.set(this.localDateKey(today));
  }

  setIncidentRecord(value: string): void {
    this.incidentAttendanceRecordId.set(value);
    const record = this.incidentDateRecords().find((item) => item.id === value);
    if (!record) return;
    this.incidentClockIn.set(this.toLocalDateTimeInput(record.clockIn));
    if (record.clockOut) this.incidentClockOut.set(this.toLocalDateTimeInput(record.clockOut));
    this.incidentWorksiteId.set(record.worksiteId);
  }

  selectIncidentWorksite(value: string): void {
    this.incidentWorksiteId.set(Number(value) || null);
  }

  submitChangeRequest(): void {
    if (this.changeRequestBusy()) return;
    const worksiteId = this.incidentWorksiteId();
    const clockIn = this.incidentClockIn();
    const clockOut = this.incidentClockOut();
    const reason = this.incidentReason().trim();
    if (!worksiteId || !clockIn || !clockOut || reason.length < 8) {
      this.changeRequestError.set('Completa las horas, la obra y un motivo de al menos 8 caracteres.');
      return;
    }
    const start = new Date(clockIn);
    const end = new Date(clockOut);
    if (!Number.isFinite(start.getTime()) || !Number.isFinite(end.getTime()) || end <= start) {
      this.changeRequestError.set('La salida debe ser posterior a la entrada.');
      return;
    }
    if (start.getTime() > this.now() || end.getTime() > this.now()) {
      this.changeRequestError.set('No puedes solicitar un fichaje con fecha u hora futura.');
      return;
    }

    this.changeRequestBusy.set(true);
    this.changeRequestError.set('');
    this.changeRequestNotice.set('');
    this.attendance.createChangeRequest({
      attendanceRecordId: this.incidentAttendanceRecordId() || null,
      worksiteId,
      clockIn: start.toISOString(),
      clockOut: end.toISOString(),
      reason,
    }).subscribe({
      next: (request) => {
        this.changeRequests.update((requests) => [request, ...requests]);
        this.changeRequestBusy.set(false);
        this.changeRequestNotice.set('Solicitud enviada. Administración revisará la corrección.');
        this.incidentAttendanceRecordId.set('');
        this.incidentClockIn.set(this.currentLocalDateTime());
        this.incidentClockOut.set(this.currentLocalDateTime());
        this.incidentReason.set('');
      },
      error: (error: HttpErrorResponse) => {
        this.changeRequestBusy.set(false);
        if (error.status === 401) {
          this.logout();
          return;
        }
        this.changeRequestError.set(error.error?.message ?? 'No se pudo enviar la solicitud.');
      },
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
    this.historyFrom.set(value > this.todayDateKey() ? this.todayDateKey() : value);
  }

  setHistoryTo(value: string): void {
    this.historyTo.set(value > this.todayDateKey() ? this.todayDateKey() : value);
  }

  clearHistoryFilters(): void {
    this.historyFrom.set('');
    this.historyTo.set('');
    this.showAllHistory.set(false);
  }

  retryDashboardData(): void {
    this.connectionIssue.set(false);
    this.error.set('');
    this.loadWorksites();
    this.loadRecords();
    this.loadChangeRequests();
    this.loadProfilePhoto();
  }

  private localDateKey(date: Date): string {
    const year = date.getFullYear();
    const month = String(date.getMonth() + 1).padStart(2, '0');
    const day = String(date.getDate()).padStart(2, '0');
    return `${year}-${month}-${day}`;
  }

  private currentLocalDateTime(): string {
    return this.toLocalDateTimeInput(new Date().toISOString());
  }

  private toLocalDateTimeInput(value: string): string {
    const date = new Date(value);
    const localDate = new Date(date.getTime() - date.getTimezoneOffset() * 60_000);
    return localDate.toISOString().slice(0, 16);
  }

  private profilePhotoStorageKey(): string | null {
    const userId = this.auth.user()?.id;
    return userId ? `fichappjes.profilePhoto:${userId}` : null;
  }

  private loadProfilePhoto(): void {
    this.auth.getProfilePhoto().subscribe({
      next: ({ profilePhoto }) => {
        const key = this.profilePhotoStorageKey();
        if (profilePhoto) {
          this.profilePhoto.set(profilePhoto);
          this.cacheProfilePhoto(profilePhoto);
        } else if (this.profilePhoto() && key) {
          this.auth.updateProfilePhoto(this.profilePhoto()).subscribe({
            next: ({ profilePhoto: savedPhoto }) => {
              this.profilePhoto.set(savedPhoto);
              this.cacheProfilePhoto(savedPhoto);
            },
          });
        }
      },
      error: () => this.profilePhotoError.set('No se pudo cargar tu foto de perfil.'),
    });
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

  private cacheProfilePhoto(photo: string | null): void {
    const key = this.profilePhotoStorageKey();
    if (!key) return;
    try {
      if (photo) localStorage.setItem(key, photo);
      else localStorage.removeItem(key);
    } catch { /* The account API remains the source of truth when browser storage is unavailable. */ }
  }

  logout(): void {
    this.auth.logout();
    void this.router.navigateByUrl('/login');
  }

  openPasswordForm(): void {
    this.rememberDialogFocus();
    this.passwordError.set('');
    this.passwordNotice.set('');
    this.passwordFormOpen.set(true);
    this.focusDialog('password-dialog');
  }

  openProfileForm(): void {
    this.rememberDialogFocus();
    const user = this.auth.user();
    this.profileName.set(user?.name ?? '');
    this.profileEmail.set(user?.email ?? '');
    this.profileError.set('');
    this.profileFormOpen.set(true);
    this.focusDialog('profile-dialog');
  }

  closeProfileForm(): void {
    if (this.profileBusy()) return;
    this.profileFormOpen.set(false);
    this.profileError.set('');
    this.restoreDialogFocus();
  }

  saveProfile(): void {
    if (this.profileBusy()) return;
    this.profileBusy.set(true);
    this.profileError.set('');
    this.auth.updateProfile(this.profileName().trim(), this.profileEmail().trim()).subscribe({
      next: () => {
        this.profileBusy.set(false);
        this.profileFormOpen.set(false);
        this.restoreDialogFocus();
        this.passwordNotice.set('Perfil actualizado.');
      },
      error: (error: HttpErrorResponse) => {
        this.profileBusy.set(false);
        if (error.status === 401) {
          this.logout();
          return;
        }
        this.profileError.set(error.error?.message ?? 'No se pudo actualizar el perfil.');
      },
    });
  }

  closePasswordForm(): void {
    if (this.passwordBusy()) return;
    this.passwordFormOpen.set(false);
    this.passwordError.set('');
    this.restoreDialogFocus();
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
        this.restoreDialogFocus();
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

  calculateWorkedSeconds(record: AttendanceRecord): number {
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
    if (error.status === 403) {
      this.connectionIssue.set(false);
      this.error.set('Tu cuenta no tiene permisos para realizar esta acción.');
      return;
    }
    this.connectionIssue.set([0, 502, 503, 504].includes(error.status));
    if (this.connectionIssue()) {
      this.error.set('No se pudo conectar con Fichappjes. Comprueba la conexión e inténtalo de nuevo.');
      return;
    }
    this.error.set(error.error?.message ?? 'No se pudo conectar con el servicio. Comprueba que la API esté iniciada.');
  }
}
