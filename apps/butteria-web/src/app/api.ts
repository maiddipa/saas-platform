import { HttpClient, HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { config } from './config';

const tokenKey = 'butteria_admin_token';
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const token = sessionStorage.getItem(tokenKey);
  const isOwnApi = req.url.startsWith(config.apiUrl + '/api/admin/') || req.url.startsWith(config.apiUrl + '/api/auth/me');
  return next(token && isOwnApi ? req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : req);
};
@Injectable({ providedIn: 'root' })
export class ApiService {
  private http = inject(HttpClient);
  get<T>(path: string) { return this.http.get<T>(config.apiUrl + path); }
  post<T>(path: string, body: unknown) { return this.http.post<T>(config.apiUrl + path, body); }
  put<T>(path: string, body: unknown) { return this.http.put<T>(config.apiUrl + path, body); }
  patch<T>(path: string, body: unknown) { return this.http.patch<T>(config.apiUrl + path, body); }
  delete(path: string) { return this.http.delete(config.apiUrl + path); }
  login(email: string, password: string) { return this.post<{token:string;role:string;companyId:string|null;email:string}>('/api/auth/login', { email, password }); }
  setToken(token: string) { sessionStorage.setItem(tokenKey, token); }
  clearToken() { sessionStorage.removeItem(tokenKey); }
  isLoggedIn() { return !!sessionStorage.getItem(tokenKey); }
}
export function errorText(err: unknown): string {
  if (err instanceof HttpErrorResponse) {
    const detail = err.error;
    if (typeof detail === 'string') return detail;
    return detail?.error ?? detail?.detail ?? `Greška servera (${err.status || 'mreža'}).`;
  }
  return 'Došlo je do neočekivane greške.';
}
