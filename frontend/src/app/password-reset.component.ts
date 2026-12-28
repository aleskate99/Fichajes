import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AuthService } from './auth.service';

@Component({
  imports: [FormsModule, RouterLink],
  selector: 'app-password-reset',
  templateUrl: './password-reset.component.html',
  styleUrl: './password-reset.component.css',
})
export class PasswordResetComponent {
  private readonly auth = inject(AuthService);
  private readonly route = inject(ActivatedRoute);
  readonly token = this.route.snapshot.queryParamMap.get('token') ?? '';
  readonly email = signal(this.route.snapshot.queryParamMap.get('email') ?? '');
  readonly isReset = computed(() => !!this.token);
  readonly busy = signal(false);
  readonly requested = signal(false);
  readonly resetDone = signal(false);
  readonly message = signal('');
  readonly error = signal('');

  requestReset(): void {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    this.message.set('');
    this.auth.requestPasswordReset(this.email().trim()).subscribe({
      next: (result) => {
        this.busy.set(false);
        this.requested.set(true);
        this.message.set(result.message);
      },
      error: (error: HttpErrorResponse) => {
        this.busy.set(false);
        this.error.set(error.status === 503
          ? 'El envío de correos no está configurado. Contacta con el administrador de la aplicación.'
          : error.error?.detail ?? error.error?.message ?? 'No se pudo solicitar el restablecimiento. Inténtalo de nuevo más tarde.');
      },
    });
  }

  resetPassword(newPassword: string): void {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    this.message.set('');
    this.auth.resetPassword(this.email().trim(), this.token, newPassword).subscribe({
      next: (result) => {
        this.busy.set(false);
        this.resetDone.set(true);
        this.message.set(result.message);
      },
      error: (error: HttpErrorResponse) => {
        this.busy.set(false);
        this.error.set(error.error?.message ?? 'No se pudo restablecer la contraseña. Comprueba el enlace e inténtalo de nuevo.');
      },
    });
  }
}
