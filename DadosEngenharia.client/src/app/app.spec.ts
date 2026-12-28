import { HttpResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { Subject } from 'rxjs';
import { App, PainelTelemetria, RegistroParquet } from './app';
import { AutenticacaoService } from './autenticacao.service';
import { GraficoTelemetria } from './grafico-telemetria';
import { TelemetriaService } from './telemetria.service';
import { vi } from 'vitest';

const graficosCriados: Array<{
  data: {
    labels: string[];
    datasets: Array<{ label: string; data: (number | null)[]; spanGaps?: boolean }>;
  };
  options: {
    locale?: string;
    plugins?: {
      tooltip?: {
        filter?: (item: { datasetIndex: number }, index: number) => boolean;
        callbacks?: {
          label?: (item: { dataIndex: number; datasetIndex: number }) => string;
          afterBody?: (items: Array<{ dataIndex: number; datasetIndex: number }>) => string[];
        };
      };
    };
  };
  update: ReturnType<typeof vi.fn>;
  destroy: ReturnType<typeof vi.fn>;
}> = [];

vi.mock('chart.js', () => ({
  CategoryScale: class {},
  Filler: class {},
  Legend: class {},
  LineController: class {},
  LineElement: class {},
  LinearScale: class {},
  PointElement: class {},
  Tooltip: class {},
  Chart: class {
    static register() {}
    data: any;
    options: any;
    update = vi.fn();
    destroy = vi.fn();
    constructor(_canvas: unknown, config: { data: any; options: any }) {
      this.data = config.data;
      this.options = config.options;
      graficosCriados.push(this);
    }
  }
}));

function montarPainel(
  registros: RegistroParquet[],
  equipamento?: string | null,
  sensor?: string | null,
  totalRegistros = registros.length
): PainelTelemetria {
  const mapa = new Map<string, RegistroParquet>();
  for (const item of registros) {
    const chave = JSON.stringify([item.equipamento, item.sensor]);
    const atual = mapa.get(chave);
    if (!atual || item.id > atual.id) mapa.set(chave, item);
  }
  const resumoSensores = Array.from(mapa.values()).sort((a, b) =>
    a.equipamento.localeCompare(b.equipamento, 'pt-BR')
  );
  const ultimosRegistros = [...registros].sort((a, b) => b.id - a.id).slice(0, 15);

  let eqEfetivo = equipamento ?? null;
  let snEfetivo = sensor ?? null;
  const existe =
    eqEfetivo != null &&
    snEfetivo != null &&
    resumoSensores.some(r => r.equipamento === eqEfetivo && r.sensor === snEfetivo);

  if (!existe) {
    eqEfetivo = resumoSensores[0]?.equipamento ?? null;
    snEfetivo = resumoSensores[0]?.sensor ?? null;
  }

  const serieGrafico =
    eqEfetivo != null && snEfetivo != null
      ? registros
          .filter(r => r.equipamento === eqEfetivo && r.sensor === snEfetivo)
          .sort((a, b) => a.id - b.id)
          .slice(-30)
      : [];

  return {
    totalRegistros,
    resumoSensores,
    ultimosRegistros,
    equipamentoSelecionado: eqEfetivo,
    sensorSelecionado: snEfetivo,
    serieGrafico
  };
}

describe('Monitoramento da simulação', () => {
  let fixture: ComponentFixture<App>;
  let http: HttpTestingController;
  const rotaStatus = '/api/simulacao/status';
  const rotaPainel = '/api/registrosparquet/painel';
  const iniciar = () => fixture.nativeElement.querySelector('.btn-iniciar') as HTMLButtonElement;
  const alerta = () => fixture.nativeElement.querySelector('[role=alert]')?.textContent;

  function esperarPainel() {
    return http.expectOne(req => req.url === rotaPainel);
  }

  function responderPainel(
    registros: RegistroParquet[],
    etag?: string,
    totalRegistros = registros.length
  ) {
    const req = esperarPainel();
    const eq = req.request.params.get('equipamento');
    const sn = req.request.params.get('sensor');
    req.flush(
      montarPainel(registros, eq, sn, totalRegistros),
      etag ? { headers: { ETag: etag } } : undefined
    );
    fixture.detectChanges();
    return req;
  }

  beforeEach(() => {
    graficosCriados.length = 0;
    TestBed.configureTestingModule({
      imports: [App],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    const auth = TestBed.inject(AutenticacaoService);
    auth.sessao.set({ autenticado: true, usuario: 'operador', nomeExibicao: 'Operador Teste', perfil: 'Operador' });
    auth.verificada.set(true);
    fixture = TestBed.createComponent(App);
    http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    responderPainel([], 'W/"1"');
  });

  afterEach(() => {
    fixture.destroy();
    http.verify();
  });

  function responder(coletorOnline: boolean, processadorOnline: boolean, ativa = false, pausada = false) {
    http.expectOne(rotaStatus).flush({
      coletorOnline, processadorOnline, servicoOnline: coletorOnline && processadorOnline,
      estado: ativa ? 'emExecucao' : pausada ? 'pausadaPorFalha' : 'parada',
      ativa, segundosRestantes: ativa || pausada ? 250 : 0, mensagem: 'Falha de serviço'
    });
    fixture.detectChanges();
  }

  it('aguarda confirmação e só libera o início com ambos online', () => {
    expect(iniciar().disabled).toBe(true);
    expect(fixture.nativeElement.textContent).toContain('Verificando');
    responder(true, true);
    expect(iniciar().disabled).toBe(false);
    expect(alerta()).toBeUndefined();
  });

  it.each([[true, false], [false, true], [false, false]])(
    'bloqueia e mostra um alerta com coletor=%s e ETL=%s', (c, e) => {
      responder(c, e);
      expect(iniciar().disabled).toBe(true);
      expect(alerta()).toContain('Início bloqueado');
      expect(fixture.nativeElement.querySelectorAll('.falha').length).toBe(Number(!c) + Number(!e));
    });

  it('mostra pausa, permite cancelar e acompanha a retomada do backend', () => {
    responder(true, true, true);
    fixture.componentInstance.sincronizarStatus();
    responder(true, false, false, true);
    expect(alerta()).toContain('cancelar a retomada');
    expect(fixture.nativeElement.textContent).toContain('Pausada por falha');
    expect(fixture.nativeElement.textContent).toContain('04:10');
    expect(fixture.nativeElement.querySelector('.btn-parar').disabled).toBe(false);
    fixture.componentInstance.sincronizarStatus();
    responder(true, true, true);
    expect(alerta()).toBeUndefined();
    expect(iniciar().disabled).toBe(true);
    expect(fixture.nativeElement.textContent).toContain('Em execução');
  });

  it('preserva registros e mostra o conflito 409 mesmo durante a pausa', () => {
    responder(true, false, false, true);
    const app = fixture.componentInstance;
    const item: RegistroParquet = {
      id: 1, dataHora: '2026-12-23T15:00:00Z', equipamento: 'Forno 01',
      sensor: 'Teste', grandeza: 'Temperatura', unidade: '°C', valor: 100
    };
    app.buscarDados();
    responderPainel([item]);
    const resumoAntes = app.resumoSensores();
    app.limparDados();
    http.expectOne('/api/simulacao/limpar').flush({}, {status: 409, statusText: 'Conflict'});
    responder(true, false, false, true);
    expect(app.resumoSensores()).toBe(resumoAntes);
    expect(fixture.nativeElement.textContent).toContain('ETL ocupado');
    expect(app.processandoAcao()).toBe(false);
  });

  it('mostra a conclusão e habilita apenas um novo início', () => {
    http.expectOne(rotaStatus).flush({coletorOnline: true, processadorOnline: true,
      servicoOnline: true, estado: 'concluida', ativa: false, segundosRestantes: 0});
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Simulação concluída');
    expect(iniciar().disabled).toBe(false);
    expect(fixture.nativeElement.querySelector('.btn-parar').disabled).toBe(true);
  });

  it('distingue falha da API de serviço offline', () => {
    http.expectOne(rotaStatus).flush(null, {status: 503, statusText: 'Indisponível'});
    fixture.detectChanges();
    expect(alerta()).toContain('Sem conexão');
    expect(fixture.nativeElement.querySelectorAll('.falha').length).toBe(0);
  });

  it('evita leituras simultâneas e preserva o painel ao receber 304', () => {
    responder(true, true);
    const app = fixture.componentInstance;
    const anterior = app.ultimosRegistros();
    app.buscarDados();
    app.buscarDados();
    const req = esperarPainel();
    expect(req.request.headers.get('If-None-Match')).toBe('W/"1"');
    req.flush(null, {status: 304, statusText: 'Not Modified'});
    expect(app.ultimosRegistros()).toBe(anterior);
    expect(app.erro()).toBeNull();
    app.buscarDados();
    responderPainel([{
      id: 1, dataHora: '2026-12-23T15:00:00Z', equipamento: 'Forno 01',
      sensor: 'Teste', grandeza: 'Temperatura', unidade: '°C', valor: 10
    }], 'W/"2"', 129600);
    expect(app.ultimosRegistros()[0].id).toBe(1);
    expect(app.totalRegistros()).toBe(129600);
  });

  it('descarta a versão anterior quando o Parquet é removido', () => {
    responder(true, true);
    const app = fixture.componentInstance;
    app.buscarDados();
    esperarPainel().flush(null, {status: 404, statusText: 'Not Found'});
    app.buscarDados();
    const req = esperarPainel();
    expect(req.request.headers.has('If-None-Match')).toBe(false);
    req.flush(montarPainel([]));
  });

  it('mantém seletor, card e série sincronizados ao carregar e trocar de sensor', () => {
    responder(true, true);
    const app = fixture.componentInstance;
    const sensor = 'Termopar Superior (TT-01)';
    const leituras: RegistroParquet[] = Array.from({length: 35}, (_, i) => ({
      id: i + 1, equipamento: 'Forno 01', sensor, unidade: '°C', grandeza: 'Temperatura',
      valor: i, dataHora: new Date(1700000000000 + i * 2000).toISOString()
    }));
    const todos = [{ ...leituras[0], sensor: 'Fluxo', equipamento: 'Compressor' }, ...leituras];
    app.buscarDados();
    responderPainel(todos, 'W/"v1"');

    const el = fixture.nativeElement;
    const select = el.querySelector('select');
    expect(select.value).toBe(app.chaveSerie(leituras[0]));
    expect(app.dadosGrafico().map(p => p.valor)).toEqual(leituras.slice(-30).map(p => p.valor));

    el.querySelector('.sensor-card').click();
    const reqCompressor = responderPainel(todos, 'W/"v1-comp"');
    expect(reqCompressor.request.headers.has('If-None-Match')).toBe(false);
    expect(reqCompressor.request.params.get('equipamento')).toBe('Compressor');
    expect(reqCompressor.request.params.get('sensor')).toBe('Fluxo');
    expect(select.value).toBe(app.chaveSerie({equipamento: 'Compressor', sensor: 'Fluxo'}));
    expect(app.dadosGrafico().length).toBe(1);

    select.value = app.chaveSerie(leituras[0]);
    select.dispatchEvent(new Event('change'));
    const reqForno = responderPainel(todos, 'W/"v1-forno"');
    expect(reqForno.request.params.get('equipamento')).toBe('Forno 01');
    expect(el.querySelector('.selecionado .sensor-nome').textContent).toBe(sensor);
    expect(app.dadosGrafico().length).toBe(30);
  });

  it('isola sensores de mesmo nome após novas leituras e troca de equipamento', () => {
    responder(true, true);
    const app = fixture.componentInstance;
    const a: RegistroParquet = {
      id: 1, equipamento: 'Forno 01', sensor: 'TT-01', unidade: '°C',
      grandeza: 'Temperatura', valor: 101, dataHora: '2026-12-18T12:00:00Z'
    };
    const b = {...a, equipamento: 'Forno 02', id: 2, valor: 901};
    function carregar(dados: RegistroParquet[]) {
      app.buscarDados();
      responderPainel(dados);
    }
    carregar([a, b]);
    const el = fixture.nativeElement;
    const select = el.querySelector('select');
    expect(select.options.length).toBe(2);
    expect(app.dadosGrafico()).toEqual([a]);

    el.querySelectorAll('.sensor-card')[1].click();
    responderPainel([a, b]);
    expect(select.value).toBe(app.chaveSerie(b));

    const nova = {...a, id: 3, valor: 102, dataHora: '2026-12-18T12:00:02Z'};
    carregar([a, b, nova]);
    expect(app.dadosGrafico()).toEqual([b]);
    expect(el.querySelectorAll('.selecionado').length).toBe(1);

    select.value = app.chaveSerie(a);
    select.dispatchEvent(new Event('change'));
    responderPainel([a, b, nova]);
    expect(app.dadosGrafico()).toEqual([a, nova]);

    carregar([b]);
    expect(select.value).toBe(app.chaveSerie(b));
    expect(app.dadosGrafico()).toEqual([b]);
  });

  it('impede que resposta atrasada de outro sensor sobrescreva o gráfico atual', () => {
    responder(true, true);
    const app = fixture.componentInstance;
    const service = TestBed.inject(TelemetriaService);

    const forno: RegistroParquet = {
      id: 1, dataHora: '2026-12-23T15:00:00Z', equipamento: 'Forno 01',
      sensor: 'Termopar Superior (TT-01)', grandeza: 'Temperatura', unidade: '°C',
      valor: 1467.5, valorReferencia: 1465, desvioReferencia: 2.5
    };
    const bancada: RegistroParquet = {
      id: 2, dataHora: '2026-12-23T15:00:02Z', equipamento: 'Bancada Zero',
      sensor: 'Sensor Zero (Z-01)', grandeza: 'Diferencial', unidade: 'Pa',
      valor: 1.25, valorReferencia: 0, desvioReferencia: 1.25
    };

    const respostaAtrasadaForno = new Subject<HttpResponse<PainelTelemetria>>();
    const respostaAtualBancada = new Subject<HttpResponse<PainelTelemetria>>();
    const spy = vi.spyOn(service, 'obterPainel')
      .mockReturnValueOnce(respostaAtrasadaForno.asObservable())
      .mockReturnValueOnce(respostaAtualBancada.asObservable());

    // Consulta 1 sai para Forno 01 e fica pendente
    app.buscarDados();
    expect(spy).toHaveBeenCalledTimes(1);

    // Antes da resposta 1 chegar, usuário troca para Bancada Zero
    app.selecionarSerie(app.chaveSerie(bancada));
    expect(spy).toHaveBeenCalledTimes(2);

    // Resposta da Bancada Zero chega primeiro
    respostaAtualBancada.next(new HttpResponse({
      body: montarPainel([forno, bancada], bancada.equipamento, bancada.sensor),
      headers: undefined
    }));
    respostaAtualBancada.complete();
    fixture.detectChanges();

    expect(app.serieSelecionada()).toBe(app.chaveSerie(bancada));
    expect(app.dadosGrafico()).toEqual([bancada]);

    // Resposta atrasada do Forno 01 chega depois (simulando emissão tardia)
    respostaAtrasadaForno.next(new HttpResponse({
      body: montarPainel([forno, bancada], forno.equipamento, forno.sensor),
      headers: undefined
    }));
    respostaAtrasadaForno.complete();
    fixture.detectChanges();

    // O gráfico e os indicadores permanecem no sensor Bancada Zero
    expect(app.serieSelecionada()).toBe(app.chaveSerie(bancada));
    expect(app.dadosGrafico()).toEqual([bancada]);
    const indicadores = Array.from(
      (fixture.nativeElement as HTMLElement).querySelectorAll('.grafico-indicadores strong')
    ).map(n => n.textContent?.trim());
    expect(indicadores).toEqual(['1,25 Pa', '0,00 Pa', '+1,25 Pa']);
  });

  it('padroniza localização pt-BR em cards, tabela, indicadores e tooltip', () => {
    responder(true, true);
    const app = fixture.componentInstance;
    const leitura: RegistroParquet = {
      id: 10,
      dataHora: '2026-12-23T15:00:00Z',
      equipamento: 'Forno 01',
      sensor: 'Termopar Superior (TT-01)',
      grandeza: 'Temperatura',
      unidade: '°C',
      valor: 1474.2,
      valorReferencia: 1465,
      desvioReferencia: 9.2
    };
    app.buscarDados();
    responderPainel([leitura]);

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('.sensor-card .valor-destaque')?.textContent?.trim()).toBe('1.474,20 °C');
    expect(el.querySelector('tbody .valor-tabela')?.textContent?.trim()).toBe('1.474,20 °C');

    const indicadores = Array.from(el.querySelectorAll('.grafico-indicadores strong')).map(n => n.textContent?.trim());
    expect(indicadores).toEqual(['1.474,20 °C', '1.465,00 °C', '+9,20 °C']);

    expect(graficosCriados.length).toBe(1);
    const grafico = graficosCriados[0];
    expect(grafico.options.locale).toBe('pt-BR');
    const cb = grafico.options.plugins?.tooltip?.callbacks;
    expect(cb?.label?.({ dataIndex: 0, datasetIndex: 0 })).toBe('Medição: 1.474,20 °C');
    expect(cb?.afterBody?.([{ dataIndex: 0, datasetIndex: 0 }])).toEqual([
      'Referência: 1.465,00 °C',
      'Desvio: +9,20 °C'
    ]);
  });

  it('preserva referência zero e desvio zero sem confundir zero com nulo', () => {
    responder(true, true);
    const app = fixture.componentInstance;
    const leituras: RegistroParquet[] = [
      {
        id: 1, dataHora: '2026-12-23T15:00:00Z', equipamento: 'Bancada Zero',
        sensor: 'Sensor Zero (Z-01)', grandeza: 'Diferencial', unidade: 'Pa',
        valor: -0.75, valorReferencia: 0, desvioReferencia: -0.75
      },
      {
        id: 2, dataHora: '2026-12-23T15:00:02Z', equipamento: 'Bancada Zero',
        sensor: 'Sensor Zero (Z-01)', grandeza: 'Diferencial', unidade: 'Pa',
        valor: 0, valorReferencia: 0, desvioReferencia: -0
      }
    ];
    app.buscarDados();
    responderPainel(leituras);

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('.sensor-card .valor-destaque')?.textContent?.trim()).toBe('0,00 Pa');
    expect(el.querySelector('tbody .valor-tabela')?.textContent?.trim()).toBe('0,00 Pa');
    const indicadores = Array.from(el.querySelectorAll('.grafico-indicadores strong')).map(n => n.textContent?.trim());
    expect(indicadores).toEqual(['0,00 Pa', '0,00 Pa', '0,00 Pa']);

    const grafico = graficosCriados[0];
    expect(grafico.data.datasets[0].data).toEqual([-0.75, 0]);
    expect(grafico.data.datasets[1].data).toEqual([0, 0]);
    expect(grafico.data.datasets[1].spanGaps).toBe(false);

    const cb = grafico.options.plugins?.tooltip?.callbacks;
    expect(cb?.label?.({ dataIndex: 0, datasetIndex: 0 })).toBe('Medição: -0,75 Pa');
    expect(cb?.afterBody?.([{ dataIndex: 0, datasetIndex: 0 }])).toEqual([
      'Referência: 0,00 Pa',
      'Desvio: -0,75 Pa'
    ]);
    expect(cb?.label?.({ dataIndex: 1, datasetIndex: 0 })).toBe('Medição: 0,00 Pa');
    expect(cb?.afterBody?.([{ dataIndex: 1, datasetIndex: 0 }])).toEqual([
      'Referência: 0,00 Pa',
      'Desvio: 0,00 Pa'
    ]);
  });

  it('trata referência nula (Parquet legado) e medição nula sem converter em zero', () => {
    responder(true, true);
    const app = fixture.componentInstance;
    const leituras: RegistroParquet[] = [
      {
        id: 1, dataHora: '2026-12-23T15:00:00Z', equipamento: 'Forno 01',
        sensor: 'Termopar Superior (TT-01)', grandeza: 'Temperatura', unidade: '°C',
        valor: 1458.2, valorReferencia: null, desvioReferencia: null
      },
      {
        id: 2, dataHora: '2026-12-23T15:00:02Z', equipamento: 'Forno 01',
        sensor: 'Termopar Superior (TT-01)', grandeza: 'Temperatura', unidade: '°C',
        valor: null, valorReferencia: 1465, desvioReferencia: null
      }
    ];
    app.buscarDados();
    responderPainel(leituras);

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('.sensor-card .valor-destaque')?.textContent?.trim()).toBe('—');
    expect(el.querySelectorAll('tbody .valor-tabela')[0]?.textContent?.trim()).toBe('—');
    expect(el.querySelectorAll('tbody .valor-tabela')[1]?.textContent?.trim()).toBe('1.458,20 °C');

    const indicadores = Array.from(el.querySelectorAll('.grafico-indicadores strong')).map(n => n.textContent?.trim());
    expect(indicadores).toEqual(['—', '1.465,00 °C', '—']);

    const grafico = graficosCriados[0];
    expect(grafico.data.datasets[0].data).toEqual([1458.2, null]);
    expect(grafico.data.datasets[0].spanGaps).toBe(false);
    expect(grafico.data.datasets[1].data).toEqual([null, 1465]);

    const tooltip = grafico.options.plugins?.tooltip;
    expect(tooltip?.filter?.({ datasetIndex: 1 }, 0)).toBe(true);
    expect(tooltip?.filter?.({ datasetIndex: 1 }, 1)).toBe(false);
    expect(tooltip?.callbacks?.label?.({ dataIndex: 0, datasetIndex: 0 })).toBe('Medição: 1.458,20 °C');
    expect(tooltip?.callbacks?.afterBody?.([{ dataIndex: 0, datasetIndex: 0 }])).toEqual([
      'Referência: —',
      'Desvio: —'
    ]);
    expect(tooltip?.callbacks?.label?.({ dataIndex: 1, datasetIndex: 1 })).toBe('Medição: —');
    expect(tooltip?.callbacks?.afterBody?.([{ dataIndex: 1, datasetIndex: 1 }])).toEqual([
      'Referência: 1.465,00 °C',
      'Desvio: —'
    ]);
    expect(app.formatarMedicao(Number.NaN, '°C')).toBe('—');
    expect(app.formatarMedicao(Number.POSITIVE_INFINITY, '°C')).toBe('—');
  });

  it('atualiza datasets, rótulos, indicadores e tooltip ao alternar sensores sem recriar o gráfico', () => {
    responder(true, true);
    const app = fixture.componentInstance;
    const forno: RegistroParquet = {
      id: 1, dataHora: '2026-12-23T15:00:00Z', equipamento: 'Forno 01',
      sensor: 'Termopar Superior (TT-01)', grandeza: 'Temperatura', unidade: '°C',
      valor: 1451.72, valorReferencia: 1465, desvioReferencia: -13.28
    };
    const bancada: RegistroParquet = {
      id: 2, dataHora: '2026-12-23T15:00:02Z', equipamento: 'Bancada Zero',
      sensor: 'Sensor Zero (Z-01)', grandeza: 'Diferencial', unidade: 'Pa',
      valor: 1.25, valorReferencia: 0, desvioReferencia: 1.25
    };
    app.buscarDados();
    responderPainel([forno, bancada]);

    expect(graficosCriados.length).toBe(1);
    const grafico = graficosCriados[0];
    expect(grafico.data.datasets[1].label).toBe('Referência (°C)');
    expect(grafico.data.datasets[1].data).toEqual([1465]);

    const el = fixture.nativeElement as HTMLElement;
    (el.querySelectorAll('.sensor-card')[0] as HTMLElement).click();
    responderPainel([forno, bancada]);

    expect(graficosCriados.length).toBe(1);
    expect(grafico.destroy).not.toHaveBeenCalled();
    expect(grafico.update).toHaveBeenCalledTimes(1);
    expect(grafico.data.datasets[0].data).toEqual([1.25]);
    expect(grafico.data.datasets[1].label).toBe('Referência (Pa)');
    expect(grafico.data.datasets[1].data).toEqual([0]);

    const indicadoresBancada = Array.from(el.querySelectorAll('.grafico-indicadores strong')).map(n => n.textContent?.trim());
    expect(indicadoresBancada).toEqual(['1,25 Pa', '0,00 Pa', '+1,25 Pa']);
    const cb = grafico.options.plugins?.tooltip?.callbacks;
    expect(cb?.label?.({ dataIndex: 0, datasetIndex: 0 })).toBe('Medição: 1,25 Pa');
    expect(cb?.afterBody?.([{ dataIndex: 0, datasetIndex: 0 }])).toEqual([
      'Referência: 0,00 Pa',
      'Desvio: +1,25 Pa'
    ]);

    const select = el.querySelector('select') as HTMLSelectElement;
    select.value = app.chaveSerie(forno);
    select.dispatchEvent(new Event('change'));
    responderPainel([forno, bancada]);

    expect(grafico.update).toHaveBeenCalledTimes(2);
    expect(grafico.data.datasets[0].label).toBe('Medição (°C)');
    expect(grafico.data.datasets[1].label).toBe('Referência (°C)');
    expect(grafico.data.datasets[1].data).toEqual([1465]);
    expect(cb?.afterBody?.([{ dataIndex: 0, datasetIndex: 0 }])).toEqual([
      'Referência: 1.465,00 °C',
      'Desvio: -13,28 °C'
    ]);
  });

  it('usa legenda compacta e unidade do ponto mais recente para telas móveis (B-05)', () => {
    responder(true, true);
    const app = fixture.componentInstance;
    const pontos: RegistroParquet[] = [
      {
        id: 1, dataHora: '2026-12-23T15:00:00Z', equipamento: 'Forno 01',
        sensor: 'Termopar Superior (TT-01)', grandeza: 'Temperatura', unidade: 'K',
        valor: 1738.15, valorReferencia: null, desvioReferencia: null
      },
      {
        id: 2, dataHora: '2026-12-23T15:00:02Z', equipamento: 'Forno 01',
        sensor: 'Termopar Superior (TT-01)', grandeza: 'Temperatura', unidade: '°C',
        valor: 1467.5, valorReferencia: 1465, desvioReferencia: 2.5
      }
    ];
    app.buscarDados();
    responderPainel(pontos);

    const grafico = graficosCriados[0];
    expect(grafico.data.datasets[0].label).toBe('Medição (°C)');
    expect(grafico.data.datasets[1].label).toBe('Referência (°C)');
  });

  it('preserva os dados e reconcilia o estado quando a limpeza excede o timeout (B-06)', () => {
    responder(true, true);
    const app = fixture.componentInstance;
    const leitura: RegistroParquet = {
      id: 1, dataHora: '2026-12-23T15:00:00Z', equipamento: 'Forno 01',
      sensor: 'Termopar Superior (TT-01)', grandeza: 'Temperatura', unidade: '°C',
      valor: 1467.5, valorReferencia: 1465, desvioReferencia: 2.5
    };
    app.buscarDados();
    responderPainel([leitura], 'W/"v1"');
    const dadosAntes = app.dadosGrafico();

    app.limparDados();
    const reqLimpar = http.expectOne('/api/simulacao/limpar');
    reqLimpar.error(new ProgressEvent('error'), { status: 0, statusText: 'Unknown Error' });

    expect(app.dadosGrafico()).toBe(dadosAntes);
    expect(app.totalRegistros()).toBe(1);
    expect(app.processandoAcao()).toBe(false);
    expect(app.avisoLimpeza()).toContain('Tempo esgotado');

    responder(true, true);
    const reqReconcilia = responderPainel([leitura], 'W/"v1"');
    expect(reqReconcilia.request.headers.has('If-None-Match')).toBe(false);
  });

  it('oculta controles de operação para o perfil Visitante e trata HTTP 403 preservando os dados', () => {
    const auth = TestBed.inject(AutenticacaoService);
    auth.sessao.set({ autenticado: true, usuario: 'visitante', nomeExibicao: 'Visitante', perfil: 'Visitante' });
    responder(true, true);

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('.btn-iniciar')).toBeNull();
    expect(el.querySelector('.btn-parar')).toBeNull();
    expect(el.querySelector('.btn-limpar')).toBeNull();
    expect(el.textContent).toContain('Somente leitura');

    const app = fixture.componentInstance;
    const leitura: RegistroParquet = {
      id: 1, dataHora: '2026-12-24T12:00:00Z', equipamento: 'Forno 01',
      sensor: 'TT-01', grandeza: 'Temperatura', unidade: '°C', valor: 1465
    };
    app.buscarDados();
    responderPainel([leitura]);

    app.limparDados();
    http.expectOne('/api/simulacao/limpar').flush(
      { mensagem: 'Acesso restrito ao perfil Operador.' },
      { status: 403, statusText: 'Forbidden' }
    );
    fixture.detectChanges();
    expect(app.totalRegistros()).toBe(1);
    expect(alerta()).toContain('Operador');
  });

  it('encerra sessão local e redireciona para /entrar quando a API retorna HTTP 401', () => {
    const router = TestBed.inject(Router);
    const navSpy = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    const auth = TestBed.inject(AutenticacaoService);

    http.expectOne(rotaStatus).flush(
      { mensagem: 'Autenticação necessária.' },
      { status: 401, statusText: 'Unauthorized' }
    );

    expect(auth.autenticado()).toBe(false);
    expect(navSpy).toHaveBeenCalledWith(['/entrar'], { queryParams: { motivo: 'expirada' } });
  });

  it('associa explicitamente label e select do gráfico com id único por instância (WCAG 2-A)', () => {
    responder(true, true);
    const el = fixture.nativeElement as HTMLElement;
    const select = el.querySelector<HTMLSelectElement>('select.seletor-sensor');
    const label = el.querySelector<HTMLLabelElement>('label.seletor-label');

    expect(select).not.toBeNull();
    expect(label).not.toBeNull();
    expect(select!.id).toMatch(/^seletor-sensor-\d+$/);
    expect(label!.getAttribute('for')).toBe(select!.id);
    expect(label!.control).toBe(select);
    expect(label!.textContent?.trim()).toBe('Sensor');

    // Valida unicidade de IDs com múltiplas instâncias simultâneas do componente
    const instancia1 = TestBed.createComponent(GraficoTelemetria);
    const instancia2 = TestBed.createComponent(GraficoTelemetria);
    try {
      for (const inst of [instancia1, instancia2]) {
        inst.componentRef.setInput('resumoSensores', []);
        inst.componentRef.setInput('serieSelecionada', '');
        inst.componentRef.setInput('pontos', []);
      }
      instancia1.detectChanges();
      instancia2.detectChanges();
      const sel1 = instancia1.nativeElement.querySelector('select.seletor-sensor') as HTMLSelectElement;
      const lbl1 = instancia1.nativeElement.querySelector('label.seletor-label') as HTMLLabelElement;
      const sel2 = instancia2.nativeElement.querySelector('select.seletor-sensor') as HTMLSelectElement;
      const lbl2 = instancia2.nativeElement.querySelector('label.seletor-label') as HTMLLabelElement;

      expect(sel1.id).not.toBe(sel2.id);
      expect(sel1.id).not.toBe(select!.id);
      expect(lbl1.getAttribute('for')).toBe(sel1.id);
      expect(lbl1.control).toBe(sel1);
      expect(lbl2.getAttribute('for')).toBe(sel2.id);
      expect(lbl2.control).toBe(sel2);
    } finally {
      instancia1.destroy();
      instancia2.destroy();
    }
  });
});
