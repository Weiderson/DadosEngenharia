import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Observable, defer, finalize, map, of, shareReplay, tap } from 'rxjs';

export type PerfilUsuario = 'Visitante' | 'Operador';

export interface SessaoUsuario {
  autenticado: boolean;
  usuario: string | null;
  nomeExibicao: string | null;
  perfil: PerfilUsuario | null;
  csrfToken?: string | null;
}

export interface RespostaLogout {
  mensagem?: string;
  token?: string;
}

const SESSAO_ANONIMA: SessaoUsuario = {
  autenticado: false,
  usuario: null,
  nomeExibicao: null,
  perfil: null
};

export function normalizarTokenCsrf(valor: unknown): string | null {
  if (typeof valor !== 'string') return null;
  const limpo = valor.trim();
  return limpo.length > 0 ? limpo : null;
}

function extrairTokenObjeto(origem: unknown, campo: 'token' | 'csrfToken'): string | null {
  if (typeof origem !== 'object' || origem === null) return null;
  return normalizarTokenCsrf((origem as Record<string, unknown>)[campo]);
}

function normalizarSessao(origem: unknown): SessaoUsuario {
  if (typeof origem !== 'object' || origem === null) return SESSAO_ANONIMA;
  const dados = origem as Record<string, unknown>;
  const perfil = dados['perfil'];
  const perfilValido = perfil === 'Visitante' || perfil === 'Operador';
  if (
    dados['autenticado'] === true &&
    typeof dados['usuario'] === 'string' &&
    typeof dados['nomeExibicao'] === 'string' &&
    perfilValido
  ) {
    return {
      autenticado: true,
      usuario: dados['usuario'],
      nomeExibicao: dados['nomeExibicao'],
      perfil
    };
  }
  return SESSAO_ANONIMA;
}

function normalizarLogout(origem: unknown): RespostaLogout {
  if (typeof origem !== 'object' || origem === null) return {};
  const dados = origem as Record<string, unknown>;
  const mensagem = typeof dados['mensagem'] === 'string' ? dados['mensagem'] : undefined;
  const token = normalizarTokenCsrf(dados['token']) ?? undefined;
  return { mensagem, token };
}

@Injectable({ providedIn: 'root' })
export class AutenticacaoService {
  private http = inject(HttpClient);
  // Token antifalsificação mantido apenas em memória (nunca em cookie legível, localStorage ou sessionStorage).
  private tokenCsrf: string | null = null;
  private solicitacaoCsrf$: Observable<string | null> | null = null;
  private geracaoSessao = 0;

  sessao = signal<SessaoUsuario>(SESSAO_ANONIMA);
  verificada = signal(false);

  autenticado = computed(() => this.sessao().autenticado);
  operador = computed(() => this.sessao().autenticado && this.sessao().perfil === 'Operador');

  obterTokenCsrfAtual(): string | null {
    return this.tokenCsrf;
  }

  obterOuCarregarCsrf(): Observable<string | null> {
    if (this.tokenCsrf) return of(this.tokenCsrf);
    if (!this.solicitacaoCsrf$) {
      const requisicao$ = this.garantirCsrf().pipe(
        map(res => res.token),
        finalize(() => {
          if (this.solicitacaoCsrf$ === requisicao$) {
            this.solicitacaoCsrf$ = null;
          }
        }),
        shareReplay(1)
      );
      this.solicitacaoCsrf$ = requisicao$;
    }
    return this.solicitacaoCsrf$;
  }

  carregarSessao(): Observable<SessaoUsuario> {
    return defer(() => {
      const geracao = this.geracaoSessao;
      return this.http.get<unknown>('/api/auth/sessao', { timeout: 5000 }).pipe(
        map(res => ({
          sessao: normalizarSessao(res),
          csrfToken: extrairTokenObjeto(res, 'csrfToken')
        })),
        tap(({ sessao, csrfToken }) => {
          if (geracao !== this.geracaoSessao) return;
          this.atualizarTokenCsrf(csrfToken);
          this.sessao.set(sessao);
          this.verificada.set(true);
        }),
        map(() => this.sessao())
      );
    });
  }

  garantirCsrf(): Observable<{ token: string | null }> {
    return defer(() => {
      const geracao = this.geracaoSessao;
      return this.http.get<unknown>('/api/auth/csrf', { timeout: 5000 }).pipe(
        map(res => {
          if (geracao !== this.geracaoSessao) {
            return { token: null };
          }
          return { token: this.atualizarTokenCsrf(extrairTokenObjeto(res, 'token')) };
        })
      );
    });
  }

  entrar(usuario: string, senha: string): Observable<SessaoUsuario> {
    return defer(() => {
      const geracao = this.iniciarTransicaoSessao();
      return this.http.post<unknown>('/api/auth/login', { usuario, senha }, { timeout: 8000 }).pipe(
        map(res => ({
          sessao: normalizarSessao(res),
          csrfToken: extrairTokenObjeto(res, 'csrfToken')
        })),
        tap(({ sessao, csrfToken }) => {
          if (geracao !== this.geracaoSessao) {
            throw new Error('A tentativa de login foi substituída por outra sessão.');
          }
          this.iniciarTransicaoSessao();
          this.atualizarTokenCsrf(csrfToken);
          this.sessao.set(sessao);
          this.verificada.set(true);
        }),
        map(() => this.sessao())
      );
    });
  }

  sair(): Observable<RespostaLogout> {
    return defer(() => {
      const geracao = this.iniciarTransicaoSessao();
      return this.http.post<unknown>('/api/auth/logout', {}, { timeout: 5000 }).pipe(
        map(res => normalizarLogout(res)),
        tap(res => {
          if (geracao !== this.geracaoSessao) return;
          this.iniciarTransicaoSessao();
          this.sessao.set(SESSAO_ANONIMA);
          this.verificada.set(true);
          this.atualizarTokenCsrf(res.token);
        })
      );
    });
  }

  invalidarSessaoLocal(): void {
    this.iniciarTransicaoSessao();
    this.tokenCsrf = null;
    this.sessao.set(SESSAO_ANONIMA);
    this.verificada.set(true);
  }

  private iniciarTransicaoSessao(): number {
    this.geracaoSessao++;
    this.solicitacaoCsrf$ = null;
    return this.geracaoSessao;
  }

  private atualizarTokenCsrf(token: unknown): string | null {
    this.tokenCsrf = normalizarTokenCsrf(token);
    return this.tokenCsrf;
  }
}
