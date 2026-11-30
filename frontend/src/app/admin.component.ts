import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule, NgForm } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Observable } from 'rxjs';
import { AdminService, WorkerAccount } from './admin.service';
import { AuthService } from './auth.service';
import { Worksite } from './attendance.service';

@Component({
  imports: [FormsModule, RouterLink],
  selector: 'app-admin',
  templateUrl: './admin.component.html',
  styleUrl: './admin.component.css',
})
export class AdminComponent {
  private readonly admin = inject(AdminService);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  readonly worksites = signal<Worksite[]>([]);
  readonly workers = signal<WorkerAccount[]>([]);
  readonly workerSearch = signal('');
  readonly activeWorkers = computed(() => this.workers().filter((worker) => worker.isActive).length);
  readonly filteredWorkers = computed(() => {
    const query = this.workerSearch().trim().toLocaleLowerCase('es');
    return this.workers().filter((worker) =>
      `${worker.fullName} ${worker.email}`.toLocaleLowerCase('es').includes(query),
    );
  });
  readonly busy = signal(false);
  readonly error = signal('');
  readonly notice = signal('');

  constructor() {
    this.reload();
  }

  reload(): void {
    this.admin.getWorksites().subscribe({
      next: (worksites) => this.worksites.set(worksites),
      error: (error: HttpErrorResponse) => this.showError(error),
    });
    this.admin.getWorkers().subscribe({
      next: (workers) => this.workers.set(workers),
      error: (error: HttpErrorResponse) => this.showError(error),
    });
  }

  createWorksite(form: NgForm): void {
    const { name, location } = form.value as { name: string; location: string };
    if (this.busy()) return;
    this.run(() => this.admin.createWorksite(name, location), (worksite) => {
      this.worksites.update((items) => [...items, worksite].sort((a, b) => a.name.localeCompare(b.name, 'es')));
      form.resetForm();
      return `Obra «${worksite.name}» creada.`;
    });
  }

  createWorker(form: NgForm): void {
    const { fullName, email, password } = form.value as { fullName: string; email: string; password: string };
    if (this.busy()) return;
    this.run(() => this.admin.createWorker(email, fullName, password), (worker) => {
      this.workers.update((items) => [...items, worker].sort((a, b) => a.fullName.localeCompare(b.fullName, 'es')));
      form.resetForm();
      return `Acceso creado para ${worker.fullName}. Comunícale la contraseña inicial de forma segura.`;
    });
  }

  toggleWorksite(worksite: Worksite): void {
    this.run(() => this.admin.updateWorksite(worksite.id, { isActive: !worksite.isActive }), (updated) => {
      this.worksites.update((items) => items.map((item) => item.id === updated.id ? updated : item));
      return updated.isActive ? `Obra «${updated.name}» activada.` : `Obra «${updated.name}» archivada.`;
    });
  }

  deleteWorksite(worksite: Worksite): void {
    const confirmed = window.confirm(
      `¿Eliminar la obra «${worksite.name}»? Esta acción no se puede deshacer.`,
    );
    if (!confirmed || this.busy()) return;
    this.run(() => this.admin.deleteWorksite(worksite.id), () => {
      this.worksites.update((items) => items.filter((item) => item.id !== worksite.id));
      return `Obra «${worksite.name}» eliminada.`;
    });
  }

  toggleWorker(worker: WorkerAccount): void {
    this.run(() => this.admin.setWorkerActive(worker.id, !worker.isActive), (updated) => {
      this.workers.update((items) => items.map((item) => item.id === updated.id ? updated : item));
      return updated.isActive ? `Acceso de ${updated.fullName} activado.` : `Acceso de ${updated.fullName} desactivado.`;
    });
  }

  logout(): void {
    this.auth.logout();
    void this.router.navigateByUrl('/login');
  }

  private run<T>(action: () => Observable<T>, onSuccess: (value: T) => string): void {
    this.busy.set(true);
    this.error.set('');
    this.notice.set('');
    action().subscribe({
      next: (value) => {
        this.notice.set(onSuccess(value));
        this.busy.set(false);
      },
      error: (error: HttpErrorResponse) => {
        this.showError(error);
        this.busy.set(false);
      },
    });
  }

  private showError(error: HttpErrorResponse): void {
    this.error.set(error.error?.message ?? error.error?.errors?.join(' ') ?? 'No se pudo completar la operación.');
  }
}
