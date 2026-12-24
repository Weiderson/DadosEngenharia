import { Component, OnInit, inject } from '@angular/core';
import { Router } from '@angular/router';
import { AutenticacaoService } from './autenticacao.service';

@Component({
  selector: 'app-root',
  standalone: false,
  template: `
    <header>
      <nav aria-label="Navegação principal">
        <a class="marca" routerLink="/">
          <svg lucideActivity aria-hidden="true"></svg>DadosEngenharia
        </a>
        <a routerLink="/" routerLinkActive="atual" [routerLinkActiveOptions]="{exact:true}"
           ariaCurrentWhenActive="page"><svg lucideLayoutDashboard aria-hidden="true"></svg>Painel</a>
        <a routerLink="/sobre" routerLinkActive="atual" ariaCurrentWhenActive="page">
          <svg lucideInfo aria-hidden="true"></svg>Sobre
        </a>
        <div class="conta">
          @if (auth.autenticado()) {
            <span class="usuario-badge" [class.operador]="auth.operador()">
              @if (auth.operador()) {
                <svg lucideShieldCheck aria-hidden="true"></svg>
              } @else {
                <svg lucideEye aria-hidden="true"></svg>
              }
              <strong>{{ auth.sessao().nomeExibicao }}</strong>
              <small>{{ auth.sessao().perfil }}</small>
            </span>
            <a class="acao-conta" [routerLink]="['/entrar']" [queryParams]="{ trocar: 1 }" title="Alternar usuário">
              <svg lucideArrowLeftRight aria-hidden="true"></svg><span>Alternar</span>
            </a>
            <button type="button" class="acao-conta btn-sair" (click)="sair()" title="Sair da sessão">
              <svg lucideLogOut aria-hidden="true"></svg><span>Sair</span>
            </button>
          } @else {
            <a class="acao-conta" routerLink="/entrar" routerLinkActive="atual">
              <svg lucideLogIn aria-hidden="true"></svg><span>Entrar</span>
            </a>
          }
        </div>
      </nav>
    </header>
    <main><router-outlet /></main>
  `,
  styles: `
    header { background:#0b1324; border-bottom:1px solid #283750 }
    nav { max-width:1200px; padding:.25rem 1.5rem; margin:auto; display:flex; flex-wrap:wrap; align-items:center; gap:.5rem 1.25rem }
    a { color:#aabbcf; display:flex; gap:.45rem; align-items:center; text-decoration:none;
        font-weight:600; padding:.85rem 0; border-bottom:2px solid transparent }
    a:hover,.atual { color:#7dd3fc }
    .atual { border-color:#38bdf8 }
    .marca { margin-right:auto; color:#f8fafc; letter-spacing:-.4px; font-size:1.1rem }
    svg { width:17px; height:17px; flex:none }
    .marca svg { color:#38bdf8; width:24px; height:24px }
    .conta { display:flex; flex-wrap:wrap; align-items:center; gap:.5rem; margin-left:.5rem }
    .usuario-badge { display:inline-flex; align-items:center; gap:.4rem; padding:.3rem .65rem;
      border-radius:999px; background:#152238; border:1px solid #334155; color:#e2e8f0; font-size:.82rem }
    .usuario-badge.operador { border-color:rgba(34,197,94,.45); color:#bbf7d0 }
    .usuario-badge svg { width:15px; height:15px; color:#38bdf8 }
    .usuario-badge.operador svg { color:#4ade80 }
    .usuario-badge small { color:#94a3b8; font-weight:600 }
    .acao-conta { padding:.35rem .65rem; border-radius:7px; border:1px solid #334155;
      background:#132033; color:#cbd5e1; font-size:.82rem; font-weight:600; display:inline-flex;
      align-items:center; gap:.35rem; cursor:pointer; font-family:inherit }
    .acao-conta:hover { border-color:#38bdf8; color:#7dd3fc }
    .btn-sair:hover { border-color:#f87171; color:#fecaca }
    @media(max-width:720px) {
      nav { padding:.35rem .8rem; gap:.35rem .75rem; font-size:.88rem }
      .conta { width:100%; margin-left:0; padding-bottom:.45rem; justify-content:flex-end }
    }
    @media(max-width:440px) {
      .marca { font-size:.95rem; gap:.25rem }
      nav > a:not(.marca) svg { display:none }
      .conta { justify-content:space-between }
      .usuario-badge { font-size:.76rem; padding:.25rem .5rem }
      .acao-conta { font-size:.76rem; padding:.3rem .5rem }
    }
  `
})
export class Shell implements OnInit {
  readonly auth = inject(AutenticacaoService);
  private router = inject(Router);

  ngOnInit(): void {
    this.auth.carregarSessao().subscribe({ error: () => {} });
  }

  sair(): void {
    this.auth.sair().subscribe({
      next: () => { void this.router.navigateByUrl('/entrar'); },
      error: () => {
        this.auth.invalidarSessaoLocal();
        void this.router.navigateByUrl('/entrar');
      }
    });
  }
}
