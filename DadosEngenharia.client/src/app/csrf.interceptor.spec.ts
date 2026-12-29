import {
  HttpClient,
  HttpErrorResponse,
  HttpHeaders,
  provideHttpClient,
  withInterceptors,
  withNoXsrfProtection
} from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { forkJoin } from 'rxjs';
import { AutenticacaoService } from './autenticacao.service';
import {
  CODIGO_ERRO_CSRF_INDISPONIVEL,
  csrfInterceptor,
  deveEnviarCsrf
} from './csrf.interceptor';

describe('csrfInterceptor e token antifalsificação em memória', () => {
  let http: HttpClient;
  let controller: HttpTestingController;
  let auth: AutenticacaoService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withNoXsrfProtection(), withInterceptors([csrfInterceptor])),
        provideHttpClientTesting()
      ]
    });
    http = TestBed.inject(HttpClient);
    controller = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AutenticacaoService);
  });

  afterEach(() => {
    controller.verify();
  });

  it('restringe o envio de X-XSRF-TOKEN apenas a métodos mutáveis da própria API', () => {
    expect(deveEnviarCsrf('GET', '/api/simulacao/status')).toBe(false);
    expect(deveEnviarCsrf('HEAD', '/api/simulacao/status')).toBe(false);
    expect(deveEnviarCsrf('OPTIONS', '/api/simulacao/status')).toBe(false);
    expect(deveEnviarCsrf('POST', '')).toBe(false);
    expect(deveEnviarCsrf('POST', '/api/auth/csrf')).toBe(false);
    expect(deveEnviarCsrf('POST', '/api/simulacao/iniciar')).toBe(true);
    expect(deveEnviarCsrf('POST', '//evil.example/api/simulacao/iniciar')).toBe(false);
    expect(deveEnviarCsrf('POST', 'https://evil.example/api/simulacao/iniciar')).toBe(false);
    expect(deveEnviarCsrf('POST', 'http://outro-dominio.local/api/auth/login')).toBe(false);
    expect(deveEnviarCsrf('POST', 'url-invalida-sem-esquema')).toBe(false);
    expect(deveEnviarCsrf('POST', `${window.location.origin}/api/simulacao/parar`)).toBe(true);
    expect(deveEnviarCsrf('POST', `${window.location.origin}/outro-caminho`)).toBe(false);
  });

  it('anexa X-XSRF-TOKEN da memória em POST /api/* e nunca envia ou busca CSRF para origens externas', () => {
    // Sem token em memória: origem externa não deve acionar /api/auth/csrf nem receber cabeçalho
    http.post('https://externo.example/api/simulacao/iniciar', {}).subscribe();
    controller.expectNone('/api/auth/csrf');
    const reqExternaSemToken = controller.expectOne('https://externo.example/api/simulacao/iniciar');
    expect(reqExternaSemToken.request.headers.has('X-XSRF-TOKEN')).toBe(false);
    reqExternaSemToken.flush({});

    auth.carregarSessao().subscribe();
    controller.expectOne('/api/auth/sessao').flush({
      autenticado: true,
      usuario: 'operador',
      nomeExibicao: 'Operador',
      perfil: 'Operador',
      csrfToken: 'tok-sessao-1'
    });

    http.post('/api/simulacao/iniciar', {}).subscribe();
    const reqInterna = controller.expectOne('/api/simulacao/iniciar');
    expect(reqInterna.request.headers.get('X-XSRF-TOKEN')).toBe('tok-sessao-1');
    reqInterna.flush({});

    // Com token em memória: origens externas continuam sem X-XSRF-TOKEN
    http.post('https://externo.example/api/simulacao/parar', {}).subscribe();
    const reqExternaComToken = controller.expectOne('https://externo.example/api/simulacao/parar');
    expect(reqExternaComToken.request.headers.has('X-XSRF-TOKEN')).toBe(false);
    reqExternaComToken.flush({});

    expect(localStorage.getItem('XSRF-TOKEN')).toBeNull();
    expect(sessionStorage.getItem('XSRF-TOKEN')).toBeNull();
  });

  it('rotaciona token em login e logout, preserva token anônimo válido e limpa token ao expirar', () => {
    auth.carregarSessao().subscribe();
    controller.expectOne('/api/auth/sessao').flush({
      autenticado: false,
      usuario: null,
      nomeExibicao: null,
      perfil: null,
      csrfToken: 'tok-anon'
    });
    expect(auth.obterTokenCsrfAtual()).toBe('tok-anon');

    auth.entrar('operador', 'segredo').subscribe();
    const reqLogin = controller.expectOne('/api/auth/login');
    expect(reqLogin.request.headers.get('X-XSRF-TOKEN')).toBe('tok-anon');
    reqLogin.flush({
      autenticado: true,
      usuario: 'operador',
      nomeExibicao: 'Operador',
      perfil: 'Operador',
      csrfToken: 'tok-auth'
    });
    expect(auth.obterTokenCsrfAtual()).toBe('tok-auth');

    auth.sair().subscribe();
    const reqLogout = controller.expectOne('/api/auth/logout');
    expect(reqLogout.request.headers.get('X-XSRF-TOKEN')).toBe('tok-auth');
    reqLogout.flush({ mensagem: 'Sessão encerrada com sucesso.', token: 'tok-pos-logout' });
    expect(auth.obterTokenCsrfAtual()).toBe('tok-pos-logout');

    auth.invalidarSessaoLocal();
    expect(auth.obterTokenCsrfAtual()).toBeNull();
  });

  it('deduplica GET /api/auth/csrf em requisições simultâneas sem token e não entra em loop no 400', () => {
    let concluido = false;
    forkJoin([
      http.post('/api/simulacao/iniciar', {}),
      http.post('/api/simulacao/parar', {})
    ]).subscribe(() => {
      concluido = true;
    });

    const reqCsrf = controller.expectOne('/api/auth/csrf');
    reqCsrf.flush({ token: 'tok-dedup' });

    const req1 = controller.expectOne('/api/simulacao/iniciar');
    const req2 = controller.expectOne('/api/simulacao/parar');
    expect(req1.request.headers.get('X-XSRF-TOKEN')).toBe('tok-dedup');
    expect(req2.request.headers.get('X-XSRF-TOKEN')).toBe('tok-dedup');
    req1.flush({});
    req2.flush({});
    expect(concluido).toBe(true);

    let statusErro = 0;
    http.post('/api/simulacao/limpar', {}).subscribe({
      error: err => {
        statusErro = err.status;
      }
    });
    const reqErro = controller.expectOne('/api/simulacao/limpar');
    expect(reqErro.request.headers.get('X-XSRF-TOKEN')).toBe('tok-dedup');
    reqErro.flush(
      { mensagem: 'Token de proteção CSRF ausente ou inválido.' },
      { status: 400, statusText: 'Bad Request' }
    );
    expect(statusErro).toBe(400);
    controller.expectNone('/api/auth/csrf');
  });

  it('bloqueia requisição mutável com erro controlado quando token é ausente, vazio ou só espaços', () => {
    const payloadsInvalidos: Record<string, unknown>[] = [{}, { token: '' }, { token: '   \t\n  ' }];

    for (const payload of payloadsInvalidos) {
      let erroCapturado: HttpErrorResponse | null = null;
      http.post('/api/simulacao/iniciar', {}).subscribe({
        error: err => {
          erroCapturado = err;
        }
      });

      controller.expectOne('/api/auth/csrf').flush(payload);
      controller.expectNone('/api/simulacao/iniciar');

      expect(erroCapturado).toBeInstanceOf(HttpErrorResponse);
      expect(erroCapturado!.status).toBe(0);
      expect(erroCapturado!.error?.codigo).toBe(CODIGO_ERRO_CSRF_INDISPONIVEL);
      expect(auth.obterTokenCsrfAtual()).toBeNull();
    }

    // Cabeçalho explícito composto apenas por espaços também é bloqueado sem encaminhar a requisição
    let erroExplicito: HttpErrorResponse | null = null;
    http
      .post('/api/simulacao/parar', {}, { headers: new HttpHeaders({ 'X-XSRF-TOKEN': '   ' }) })
      .subscribe({
        error: err => {
          erroExplicito = err;
        }
      });
    controller.expectNone('/api/simulacao/parar');
    controller.expectNone('/api/auth/csrf');
    expect(erroExplicito).toBeInstanceOf(HttpErrorResponse);
    expect(erroExplicito!.error?.codigo).toBe(CODIGO_ERRO_CSRF_INDISPONIVEL);

    // Cabeçalho explícito válido é preservado e encaminhado
    http
      .post('/api/simulacao/parar', {}, { headers: new HttpHeaders({ 'X-XSRF-TOKEN': 'tok-manual' }) })
      .subscribe();
    const reqManual = controller.expectOne('/api/simulacao/parar');
    expect(reqManual.request.headers.get('X-XSRF-TOKEN')).toBe('tok-manual');
    reqManual.flush({});
  });

  it('trata resposta JSON inesperada limpando token anterior e impedindo envio mutável', () => {
    auth.carregarSessao().subscribe();
    controller.expectOne('/api/auth/sessao').flush({
      autenticado: true,
      usuario: 'operador',
      nomeExibicao: 'Operador',
      perfil: 'Operador',
      csrfToken: 'tok-antigo'
    });
    expect(auth.obterTokenCsrfAtual()).toBe('tok-antigo');

    // Nova resposta de sessão sem csrfToken válido não pode manter 'tok-antigo'
    auth.carregarSessao().subscribe();
    controller.expectOne('/api/auth/sessao').flush({
      autenticado: true,
      usuario: 'operador',
      nomeExibicao: 'Operador',
      perfil: 'Operador',
      csrfToken: '   '
    });
    expect(auth.obterTokenCsrfAtual()).toBeNull();

    // Resposta JSON completamente inesperada (string, null, número em token)
    auth.carregarSessao().subscribe();
    controller.expectOne('/api/auth/sessao').flush('json-inesperado' as never);
    expect(auth.autenticado()).toBe(false);
    expect(auth.obterTokenCsrfAtual()).toBeNull();

    let erroCsrf: HttpErrorResponse | null = null;
    http.post('/api/simulacao/limpar', {}).subscribe({
      error: err => {
        erroCsrf = err;
      }
    });
    controller.expectOne('/api/auth/csrf').flush({ token: 12345 } as never);
    controller.expectNone('/api/simulacao/limpar');
    expect(erroCsrf).toBeInstanceOf(HttpErrorResponse);
    expect(erroCsrf!.error?.codigo).toBe(CODIGO_ERRO_CSRF_INDISPONIVEL);
  });

  it('propaga falha HTTP de GET /api/auth/csrf sem enviar mutação nem tentar novamente em loop', () => {
    let erroCapturado: HttpErrorResponse | null = null;
    http.post('/api/simulacao/iniciar', {}).subscribe({
      error: err => {
        erroCapturado = err;
      }
    });

    controller
      .expectOne('/api/auth/csrf')
      .flush({ mensagem: 'Erro interno' }, { status: 500, statusText: 'Internal Server Error' });
    controller.expectNone('/api/simulacao/iniciar');

    expect(erroCapturado).toBeInstanceOf(HttpErrorResponse);
    expect(erroCapturado!.status).toBe(500);
    expect(auth.obterTokenCsrfAtual()).toBeNull();

    // Próxima chamada consegue disparar novo GET /api/auth/csrf (cache em voo foi limpo)
    http.post('/api/simulacao/iniciar', {}).subscribe();
    controller.expectOne('/api/auth/csrf').flush({ token: 'tok-recuperado' });
    const reqRecuperada = controller.expectOne('/api/simulacao/iniciar');
    expect(reqRecuperada.request.headers.get('X-XSRF-TOKEN')).toBe('tok-recuperado');
    reqRecuperada.flush({});
  });

  it('impede que CSRF iniciado antes de logout ou expiração sobrescreva estado ou libere mutação', () => {
    // Caso 1: expiração (invalidarSessaoLocal) durante GET /api/auth/csrf
    let erroExpirada: HttpErrorResponse | null = null;
    http.post('/api/simulacao/iniciar', {}).subscribe({
      error: err => {
        erroExpirada = err;
      }
    });
    const reqCsrfAntesExpirar = controller.expectOne('/api/auth/csrf');

    auth.invalidarSessaoLocal();
    reqCsrfAntesExpirar.flush({ token: 'tok-obsoleto-expiracao' });

    controller.expectNone('/api/simulacao/iniciar');
    expect(auth.obterTokenCsrfAtual()).toBeNull();
    expect(erroExpirada).toBeInstanceOf(HttpErrorResponse);
    expect(erroExpirada!.error?.codigo).toBe(CODIGO_ERRO_CSRF_INDISPONIVEL);

    // Caso 2: logout durante carregamento de GET /api/auth/csrf de outra operação
    let erroDuranteLogout: HttpErrorResponse | null = null;
    http.post('/api/simulacao/limpar', {}).subscribe({
      error: err => {
        erroDuranteLogout = err;
      }
    });
    const reqCsrfAntesLogout = controller.expectOne('/api/auth/csrf');

    // Usuário dispara sair(): cria nova geração e busca seu próprio token para POST /api/auth/logout
    auth.sair().subscribe();
    const reqsCsrf = controller.match('/api/auth/csrf');
    expect(reqsCsrf.length).toBe(1);
    const reqCsrfLogout = reqsCsrf[0];
    reqCsrfLogout.flush({ token: 'tok-para-logout' });

    const reqLogout = controller.expectOne('/api/auth/logout');
    expect(reqLogout.request.headers.get('X-XSRF-TOKEN')).toBe('tok-para-logout');
    reqLogout.flush({ mensagem: 'Sessão encerrada.', token: 'tok-anonimo-final' });

    // Resposta atrasada do GET /api/auth/csrf iniciado ANTES do logout chega depois
    reqCsrfAntesLogout.flush({ token: 'tok-velho-antes-logout' });

    controller.expectNone('/api/simulacao/limpar');
    expect(auth.autenticado()).toBe(false);
    expect(auth.obterTokenCsrfAtual()).toBe('tok-anonimo-final');
    expect(erroDuranteLogout).toBeInstanceOf(HttpErrorResponse);
    expect(erroDuranteLogout!.error?.codigo).toBe(CODIGO_ERRO_CSRF_INDISPONIVEL);
  });

  it('emite a sessão anônima se a resposta autenticada chegar após a invalidação', () => {
    const acessos: boolean[] = [];
    auth.carregarSessao().subscribe(sessao => acessos.push(sessao.autenticado));
    const pendente = controller.expectOne('/api/auth/sessao');

    auth.invalidarSessaoLocal();
    pendente.flush({
      autenticado: true,
      usuario: 'operador',
      nomeExibicao: 'Operador',
      perfil: 'Operador',
      csrfToken: 'tok-obsoleto'
    });

    expect(acessos).toEqual([false]);
    expect(auth.autenticado()).toBe(false);
    expect(auth.obterTokenCsrfAtual()).toBeNull();
  });

  it('impede que respostas atrasadas sobrescrevam sessão ou token após login, logout e troca de usuário', () => {
    // 1. carregarSessao atrasado não sobrescreve login concluído
    auth.carregarSessao().subscribe();
    const reqSessaoAntiga = controller.expectOne('/api/auth/sessao');

    auth.entrar('operador', 'segredo').subscribe();
    controller.expectOne('/api/auth/csrf').flush({ token: 'tok-pre-login' });
    const reqLogin = controller.expectOne('/api/auth/login');
    reqLogin.flush({
      autenticado: true,
      usuario: 'operador',
      nomeExibicao: 'Operador Demo',
      perfil: 'Operador',
      csrfToken: 'tok-operador'
    });

    // Chega a resposta antiga de /api/auth/sessao (anônima)
    reqSessaoAntiga.flush({
      autenticado: false,
      usuario: null,
      nomeExibicao: null,
      perfil: null,
      csrfToken: 'tok-anon-velho'
    });
    expect(auth.autenticado()).toBe(true);
    expect(auth.sessao().usuario).toBe('operador');
    expect(auth.obterTokenCsrfAtual()).toBe('tok-operador');

    // 2. Troca de usuário concorrente: resposta atrasada do primeiro login não sobrescreve o segundo
    const eventosLoginAnterior: string[] = [];
    auth.entrar('visitante', 'senha-vis').subscribe({
      next: () => eventosLoginAnterior.push('sucesso'),
      error: (erro: Error) => eventosLoginAnterior.push(erro.message)
    });
    const reqLoginVisitante = controller.expectOne('/api/auth/login');
    expect(reqLoginVisitante.request.headers.get('X-XSRF-TOKEN')).toBe('tok-operador');

    auth.entrar('operador', 'senha-op').subscribe();
    const reqsLogin = controller.match('/api/auth/login');
    expect(reqsLogin.length).toBe(1);
    const reqLoginOperadorNovo = reqsLogin[0];

    reqLoginOperadorNovo.flush({
      autenticado: true,
      usuario: 'operador',
      nomeExibicao: 'Operador Atual',
      perfil: 'Operador',
      csrfToken: 'tok-operador-2'
    });
    reqLoginVisitante.flush({
      autenticado: true,
      usuario: 'visitante',
      nomeExibicao: 'Visitante Atrasado',
      perfil: 'Visitante',
      csrfToken: 'tok-visitante-atrasado'
    });

    expect(auth.sessao().usuario).toBe('operador');
    expect(eventosLoginAnterior).toEqual(['A tentativa de login foi substituída por outra sessão.']);
    expect(auth.sessao().nomeExibicao).toBe('Operador Atual');
    expect(auth.obterTokenCsrfAtual()).toBe('tok-operador-2');

    // 3. Logout com payload sem token válido limpa o token autenticado anterior
    auth.sair().subscribe();
    const reqLogoutSemToken = controller.expectOne('/api/auth/logout');
    reqLogoutSemToken.flush(null);
    expect(auth.autenticado()).toBe(false);
    expect(auth.obterTokenCsrfAtual()).toBeNull();
  });
});
