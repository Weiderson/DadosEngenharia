import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import {
  LucideCircleAlert,
  LucideEye,
  LucideKeyRound,
  LucideLockKeyhole,
  LucideLogIn,
  LucideShieldCheck,
  LucideUser
} from '@lucide/angular';
import { AutenticacaoService } from './autenticacao.service';

@Component({
  selector: 'app-login',
  standalone: true,
  imports: [
    FormsModule,
    RouterLink,
    LucideCircleAlert,
    LucideEye,
    LucideKeyRound,
    LucideLockKeyhole,
    LucideLogIn,
    LucideShieldCheck,
    LucideUser
  ],
  templateUrl: './login.html',
  styleUrl: './login.css'
})
export class Login implements OnInit {
  private static proximoId = 0;
  private readonly instanciaId = ++Login.proximoId;

  readonly auth = inject(AutenticacaoService);
  private router = inject(Router);
  private route = inject(ActivatedRoute);

  readonly usuarioId = `login-usuario-${this.instanciaId}`;
  readonly senhaId = `login-senha-${this.instanciaId}`;
  usuario = '';
  senha = '';
  enviando = signal(false);
  erro = signal<string | null>(null);
  avisoExpirada = signal(false);
  modoTroca = signal(false);

  ngOnInit(): void {
    const params = this.route.snapshot.queryParamMap;
    this.avisoExpirada.set(params.get('motivo') === 'expirada');
    this.modoTroca.set(params.get('trocar') === '1');

    this.auth.carregarSessao().subscribe({
      next: sessao => {
        if (sessao.autenticado && !this.modoTroca()) {
          void this.router.navigateByUrl('/');
        }
      },
      error: () => {
        this.erro.set('Não foi possível comunicar com a API de autenticação.');
      }
    });
  }

  enviar(): void {
    const usuarioLimpo = this.usuario.trim();
    if (!usuarioLimpo || !this.senha || this.enviando()) return;

    this.erro.set(null);
    this.avisoExpirada.set(false);
    this.enviando.set(true);

    this.auth.entrar(usuarioLimpo, this.senha).subscribe({
      next: () => {
        this.senha = '';
        this.enviando.set(false);
        void this.router.navigateByUrl('/');
      },
      error: err => {
        this.senha = '';
        this.enviando.set(false);
        if (err.status === 401) {
          this.erro.set(err.error?.mensagem ?? 'Usuário ou senha inválidos.');
        } else if (err.status === 429) {
          this.erro.set(err.error?.mensagem ?? 'Muitas tentativas de login. Aguarde antes de tentar novamente.');
        } else if (err.status === 400) {
          this.auth.garantirCsrf().subscribe({ error: () => {} });
          this.erro.set('Token de segurança expirado. Tente entrar novamente.');
        } else {
          this.erro.set('Não foi possível concluir o login. Verifique a conexão com a API.');
        }
      }
    });
  }
}
