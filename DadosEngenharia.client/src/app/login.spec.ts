import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter, Router, UrlTree } from '@angular/router';
import { firstValueFrom, Observable } from 'rxjs';
import { autenticacaoGuard } from './autenticacao.guard';
import { AutenticacaoService } from './autenticacao.service';
import { Login } from './login';
import { vi } from 'vitest';

describe('Login e guarda de autenticação', () => {
  let fixture: ComponentFixture<Login>;
  let http: HttpTestingController;
  let router: Router;

  function configurar(queryParams: Record<string, string> = {}) {
    TestBed.configureTestingModule({
      imports: [Login],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { queryParamMap: convertToParamMap(queryParams) } }
        }
      ]
    });
    fixture = TestBed.createComponent(Login);
    http = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
    fixture.detectChanges();
  }

  afterEach(() => {
    fixture?.destroy();
    http?.verify();
  });

  it('autentica usuário válido e navega para o painel', () => {
    configurar();
    const navSpy = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);
    http.expectOne('/api/auth/sessao').flush({ autenticado: false, usuario: null, nomeExibicao: null, perfil: null });

    const comp = fixture.componentInstance;
    comp.usuario = 'operador';
    comp.senha = 'segredo-teste';
    comp.enviar();

    const req = http.expectOne('/api/auth/login');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ usuario: 'operador', senha: 'segredo-teste' });
    req.flush({ autenticado: true, usuario: 'operador', nomeExibicao: 'Operador', perfil: 'Operador' });

    expect(comp.senha).toBe('');
    expect(TestBed.inject(AutenticacaoService).operador()).toBe(true);
    expect(navSpy).toHaveBeenCalledWith('/');
  });

  it('exibe erro claro em credenciais inválidas (401) e bloqueio por tentativas (429)', () => {
    configurar();
    http.expectOne('/api/auth/sessao').flush({ autenticado: false, usuario: null, nomeExibicao: null, perfil: null });

    const comp = fixture.componentInstance;
    comp.usuario = 'operador';
    comp.senha = 'errada';
    comp.enviar();
    http.expectOne('/api/auth/login').flush(
      { mensagem: 'Usuário ou senha inválidos.' },
      { status: 401, statusText: 'Unauthorized' }
    );
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[role=alert]')?.textContent).toContain('Usuário ou senha inválidos');

    comp.senha = 'errada2';
    comp.enviar();
    http.expectOne('/api/auth/login').flush(
      { mensagem: 'Muitas tentativas de login. Aguarde 300 s.' },
      { status: 429, statusText: 'Too Many Requests' }
    );
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[role=alert]')?.textContent).toContain('Muitas tentativas');
  });

  it('renova CSRF automaticamente ao receber HTTP 400 e exibe aviso de sessão expirada', () => {
    configurar({ motivo: 'expirada' });
    http.expectOne('/api/auth/sessao').flush({ autenticado: false, usuario: null, nomeExibicao: null, perfil: null });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Sua sessão expirou');

    const comp = fixture.componentInstance;
    comp.usuario = 'visitante';
    comp.senha = 'abc';
    comp.enviar();
    http.expectOne('/api/auth/login').flush({}, { status: 400, statusText: 'Bad Request' });
    http.expectOne('/api/auth/csrf').flush({ token: 'novo-token' });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[role=alert]')?.textContent).toContain('Token de segurança expirado');
  });

  it('redireciona visitante não autenticado no autenticacaoGuard para /entrar', async () => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    http = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);

    const resultado$ = TestBed.runInInjectionContext(() =>
      autenticacaoGuard({} as never, {} as never)
    ) as Observable<boolean | UrlTree>;
    const promessa = firstValueFrom(resultado$);

    http.expectOne('/api/auth/sessao').flush({ autenticado: false, usuario: null, nomeExibicao: null, perfil: null });
    const destino = await promessa;
    expect(destino instanceof UrlTree).toBe(true);
    expect(router.serializeUrl(destino as UrlTree)).toBe('/entrar');
  });

  it('associa explicitamente labels e campos de login com ids únicos por instância (WCAG 2-A)', () => {
    configurar();
    http.expectOne('/api/auth/sessao').flush({ autenticado: false, usuario: null, nomeExibicao: null, perfil: null });

    const el = fixture.nativeElement as HTMLElement;
    const usuarioInput = el.querySelector<HTMLInputElement>('input[name="usuario"]');
    const senhaInput = el.querySelector<HTMLInputElement>('input[name="senha"]');
    const usuarioLabel = el.querySelector<HTMLLabelElement>(`label[for="${usuarioInput?.id}"]`);
    const senhaLabel = el.querySelector<HTMLLabelElement>(`label[for="${senhaInput?.id}"]`);

    expect(usuarioInput?.id).toMatch(/^login-usuario-\d+$/);
    expect(senhaInput?.id).toMatch(/^login-senha-\d+$/);
    expect(usuarioLabel?.control).toBe(usuarioInput);
    expect(senhaLabel?.control).toBe(senhaInput);

    const segundaInstancia = TestBed.createComponent(Login);
    try {
      segundaInstancia.detectChanges();
      http.expectOne('/api/auth/sessao').flush({ autenticado: false, usuario: null, nomeExibicao: null, perfil: null });
      const outroUsuario = segundaInstancia.nativeElement.querySelector('input[name="usuario"]') as HTMLInputElement;
      const outraSenha = segundaInstancia.nativeElement.querySelector('input[name="senha"]') as HTMLInputElement;
      expect(outroUsuario.id).not.toBe(usuarioInput!.id);
      expect(outraSenha.id).not.toBe(senhaInput!.id);
    } finally {
      segundaInstancia.destroy();
    }
  });
});
