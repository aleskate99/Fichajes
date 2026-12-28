import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Observable, tap } from 'rxjs';

export interface AuthenticatedUser {
  id: string;
  name: string;
  email: string;
  roles: string[];
}

interface LoginResponse {
  accessToken: string;
  expiresAtUtc: string;
  user: AuthenticatedUser;
}

interface StoredSession extends LoginResponse {}

const storageKey = 'fichappjes.session';

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly session = signal<StoredSession | null>(this.readSession());
  readonly user = computed(() => this.session()?.user ?? null);
  readonly accessToken = computed(() => this.session()?.accessToken ?? null);
  readonly isAuthenticated = computed(() => {
    const session = this.session();
    return !!session && Date.parse(session.expiresAtUtc) > Date.now();
  });

  login(email: string, password: string): Observable<LoginResponse> {
    return this.http.post<LoginResponse>('/api/auth/login', { email, password }).pipe(
      tap((session) => this.storeSession(session)),
    );
  }

  updateProfile(fullName: string, email: string): Observable<LoginResponse> {
    return this.http.put<LoginResponse>('/api/auth/profile', { fullName, email }).pipe(
      tap((session) => this.storeSession(session)),
    );
  }

  getProfilePhoto(): Observable<{ profilePhoto: string | null }> {
    return this.http.get<{ profilePhoto: string | null }>('/api/auth/profile-photo');
  }

  updateProfilePhoto(profilePhoto: string | null): Observable<{ profilePhoto: string | null }> {
    return this.http.put<{ profilePhoto: string | null }>('/api/auth/profile-photo', { profilePhoto });
  }

  changePassword(currentPassword: string, newPassword: string): Observable<void> {
    return this.http.post<void>('/api/auth/change-password', { currentPassword, newPassword });
  }

  requestPasswordReset(email: string): Observable<{ message: string }> {
    return this.http.post<{ message: string }>('/api/auth/forgot-password', { email });
  }

  resetPassword(email: string, token: string, newPassword: string): Observable<{ message: string }> {
    return this.http.post<{ message: string }>('/api/auth/reset-password', { email, token, newPassword });
  }

  hasRole(role: string): boolean {
    return this.isAuthenticated() && !!this.session()?.user.roles.includes(role);
  }

  logout(): void {
    this.session.set(null);
    sessionStorage.removeItem(storageKey);
  }

  private storeSession(session: StoredSession): void {
    this.session.set(session);
    sessionStorage.setItem(storageKey, JSON.stringify(session));
  }

  private readSession(): StoredSession | null {
    try {
      const saved = sessionStorage.getItem(storageKey);
      if (!saved) return null;
      const session = JSON.parse(saved) as StoredSession;
      return Date.parse(session.expiresAtUtc) > Date.now() ? session : null;
    } catch {
      return null;
    }
  }
}
