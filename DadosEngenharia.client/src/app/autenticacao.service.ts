import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Observable, tap } from 'rxjs';

export type PerfilUsuario = 'Visitante' | 'Operador';

export interface SessaoUsuario {
  autenticado: boolean;
  usuario: string | null;
  nomeExibicao: string | null;
  perfil: PerfilUsuario | null;
}

const SESSAO_ANONIMA: SessaoUsuario = {
  autenticado: false,
  usuario: null,
  nomeExibicao: null,
  perfil: null
};

@Injectable({ providedIn: 'root' })
export class AutenticacaoService {
  private http = inject(HttpClient);

  sessao = signal<SessaoUsuario>(SESSAO_ANONIMA);
  verificada = signal(false);

  autenticado = computed(() => this.sessao().autenticado);
  operador = computed(() => this.sessao().autenticado && this.sessao().perfil === 'Operador');

  carregarSessao(): Observable<SessaoUsuario> {
    return this.http.get<SessaoUsuario>('/api/auth/sessao', { timeout: 5000 }).pipe(
      tap(res => {
        this.sessao.set(res.autenticado ? res : SESSAO_ANONIMA);
        this.verificada.set(true);
      })
    );
  }

  garantirCsrf(): Observable<{ token: string }> {
    return this.http.get<{ token: string }>('/api/auth/csrf', { timeout: 5000 });
  }

  entrar(usuario: string, senha: string): Observable<SessaoUsuario> {
    return this.http.post<SessaoUsuario>('/api/auth/login', { usuario, senha }, { timeout: 8000 }).pipe(
      tap(res => {
        this.sessao.set(res.autenticado ? res : SESSAO_ANONIMA);
        this.verificada.set(true);
      })
    );
  }

  sair(): Observable<unknown> {
    return this.http.post('/api/auth/logout', {}, { timeout: 5000 }).pipe(
      tap(() => this.invalidarSessaoLocal())
    );
  }

  invalidarSessaoLocal(): void {
    this.sessao.set(SESSAO_ANONIMA);
    this.verificada.set(true);
  }
}
