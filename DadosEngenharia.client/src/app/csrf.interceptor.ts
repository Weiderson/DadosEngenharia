import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { switchMap, throwError } from 'rxjs';
import { AutenticacaoService, normalizarTokenCsrf } from './autenticacao.service';

const METODOS_SEGUROS = new Set(['GET', 'HEAD', 'OPTIONS']);
const CABECALHO_CSRF = 'X-XSRF-TOKEN';

export const CODIGO_ERRO_CSRF_INDISPONIVEL = 'CSRF_INDISPONIVEL';

function erroCsrfIndisponivel(url: string) {
  return throwError(
    () =>
      new HttpErrorResponse({
        status: 0,
        statusText: 'CSRF Token Unavailable',
        url,
        error: {
          codigo: CODIGO_ERRO_CSRF_INDISPONIVEL,
          mensagem: 'Token de segurança CSRF indisponível. Atualize a sessão e tente novamente.'
        }
      })
  );
}

export function deveEnviarCsrf(method: string, url: string): boolean {
  if (METODOS_SEGUROS.has(method.toUpperCase())) return false;
  if (!url) return false;

  if (url.startsWith('/')) {
    if (url.startsWith('//')) return false;
    return url.startsWith('/api/') && !url.startsWith('/api/auth/csrf');
  }

  try {
    const origemAtual = globalThis.location?.origin;
    if (!origemAtual) return false;
    const destino = new URL(url);
    return (
      destino.origin === origemAtual &&
      destino.pathname.startsWith('/api/') &&
      !destino.pathname.startsWith('/api/auth/csrf')
    );
  } catch {
    return false;
  }
}

export const csrfInterceptor: HttpInterceptorFn = (req, next) => {
  if (!deveEnviarCsrf(req.method, req.url)) {
    return next(req);
  }

  if (req.headers.has(CABECALHO_CSRF)) {
    const tokenExplicito = normalizarTokenCsrf(req.headers.get(CABECALHO_CSRF));
    return tokenExplicito ? next(req) : erroCsrfIndisponivel(req.url);
  }

  const auth = inject(AutenticacaoService);
  const tokenAtual = normalizarTokenCsrf(auth.obterTokenCsrfAtual());
  if (tokenAtual) {
    return next(req.clone({ setHeaders: { [CABECALHO_CSRF]: tokenAtual } }));
  }

  return auth.obterOuCarregarCsrf().pipe(
    switchMap(novoToken => {
      const tokenValido = normalizarTokenCsrf(novoToken);
      if (!tokenValido) {
        return erroCsrfIndisponivel(req.url);
      }
      return next(req.clone({ setHeaders: { [CABECALHO_CSRF]: tokenValido } }));
    })
  );
};
