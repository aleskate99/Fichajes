import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from './auth.service';

@Component({
  imports: [FormsModule, RouterLink],
  selector: 'app-login',
  templateUrl: './login.component.html',
  styleUrl: './login.component.css',
})
export class LoginComponent {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  readonly busy = signal(false);
  readonly error = signal('');

  signIn(email: string, password: string): void {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');

    this.auth.login(email.trim(), password).subscribe({
      next: (session) => {
        this.busy.set(false);
        void this.router.navigateByUrl(session.user.roles.includes('Admin') ? '/admin' : '/');
      },
      error: (error: HttpErrorResponse) => {
        this.busy.set(false);
        this.error.set(error.status === 401
          ? 'Correo o contraseña incorrectos, o cuenta desactivada.'
          : error.error?.message ?? 'No se pudo conectar con el servicio.');
      },
    });
  }
}
