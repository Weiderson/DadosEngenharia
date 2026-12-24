import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import { AutenticacaoService } from './autenticacao.service';

export const autenticacaoGuard: CanActivateFn = () => {
  const auth = inject(AutenticacaoService);
  const router = inject(Router);

  if (auth.verificada() && auth.autenticado()) {
    return true;
  }

  return auth.carregarSessao().pipe(
    map(sessao => (sessao.autenticado ? true : router.createUrlTree(['/entrar']))),
    catchError(() => {
      auth.invalidarSessaoLocal();
      return of(router.createUrlTree(['/entrar']));
    })
  );
};
