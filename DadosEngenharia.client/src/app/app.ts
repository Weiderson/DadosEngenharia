import { CommonModule } from '@angular/common';
import { Component, OnInit, OnDestroy, inject, signal, computed } from '@angular/core';
import { Router } from '@angular/router';
import { Subscription } from 'rxjs';
import { AutenticacaoService } from './autenticacao.service';
import { GraficoTelemetria } from './grafico-telemetria';
import {
  PainelTelemetria,
  RegistroParquet,
  StatusSimulacao,
  chaveSerie,
  decomporChaveSerie,
  formatarMedicao,
  formatarNumero
} from './telemetria.model';
import { TelemetriaService } from './telemetria.service';

export type { PainelTelemetria, RegistroParquet, StatusSimulacao } from './telemetria.model';

@Component({
  selector: 'app-painel',
  templateUrl: './app.html',
  standalone: true,
  imports: [CommonModule, GraficoTelemetria],
  styleUrl: './app.css'
})
export class App implements OnInit, OnDestroy {
  private telemetria = inject(TelemetriaService);
  private auth = inject(AutenticacaoService);
  private router = inject(Router);
  private timerRelogio?: ReturnType<typeof setInterval>;
  private timerDados?: ReturnType<typeof setInterval>;
  private timerStatus?: ReturnType<typeof setInterval>;
  private leitura?: Subscription;
  private etag: string | null = null;
  private consultando = false;
  private versao = 0;
  private versaoLeitura = 0;

  // Signals de estado do painel otimizado
  podeOperar = this.auth.operador;
  totalRegistros = signal<number>(0);
  resumoSensores = signal<RegistroParquet[]>([]);
  ultimosRegistros = signal<RegistroParquet[]>([]);
  dadosGrafico = signal<RegistroParquet[]>([]);

  status = signal<StatusSimulacao | null>(null);
  falhaApi = signal(false);
  pausada = computed(() => this.status()?.estado === 'pausadaPorFalha');
  avisoLimpeza = signal<string | null>(null);
  servicoOnline = computed(() => !!this.status()?.servicoOnline);
  servicos = computed(() => [
    { nome: 'Coletor de dados', online: this.status()?.coletorOnline },
    { nome: 'Processador ETL', online: this.status()?.processadorOnline }
  ]);
  segundosRestantes = signal<number>(0);
  processandoAcao = signal<boolean>(false);
  erro = signal<string | null>(null);

  readonly chaveSerie = chaveSerie;
  readonly formatarNumero = formatarNumero;
  readonly formatarMedicao = formatarMedicao;

  serieSelecionada = signal(chaveSerie({
    equipamento: 'Forno 01', sensor: 'Termopar Superior (TT-01)'
  }));

  simulacaoAtiva = computed(() => this.status()?.estado === 'emExecucao');

  tempoFormatado = computed(() => {
    const total = this.segundosRestantes();
    const min = Math.floor(total / 60).toString().padStart(2, '0');
    const seg = (total % 60).toString().padStart(2, '0');
    return `${min}:${seg}`;
  });

  selecionarSerie(chave: string): void {
    if (chave === this.serieSelecionada()) return;
    this.serieSelecionada.set(chave);
    this.etag = null;
    this.buscarDados(true);
  }

  ngOnInit(): void {
    this.buscarDados();
    this.sincronizarStatus();

    this.timerRelogio = setInterval(() => {
      if (this.simulacaoAtiva() && this.segundosRestantes() > 0) {
        this.segundosRestantes.update(s => s - 1);
      }
    }, 1000);

    this.timerDados = setInterval(() => this.buscarDados(), 2000);
    this.timerStatus = setInterval(() => this.sincronizarStatus(), 2000);
  }

  private encerrarTimers(): void {
    clearInterval(this.timerRelogio);
    clearInterval(this.timerDados);
    this.leitura?.unsubscribe();
    clearInterval(this.timerStatus);
  }

  private tratarSessaoExpirada(): void {
    this.encerrarTimers();
    this.auth.invalidarSessaoLocal();
    void this.router.navigate(['/entrar'], { queryParams: { motivo: 'expirada' } });
  }

  ngOnDestroy(): void {
    this.encerrarTimers();
  }

  private limparEstadoLeituras(): void {
    this.totalRegistros.set(0);
    this.resumoSensores.set([]);
    this.ultimosRegistros.set([]);
    this.dadosGrafico.set([]);
  }

  buscarDados(forcar = false): void {
    if (!forcar && this.leitura && !this.leitura.closed) return;
    if (forcar) {
      this.leitura?.unsubscribe();
    }

    const versaoRequisicao = ++this.versaoLeitura;
    const chaveSolicitada = this.serieSelecionada();
    const serie = decomporChaveSerie(chaveSolicitada);
    const etagEnviado = forcar ? null : this.etag;

    this.leitura = this.telemetria
      .obterPainel(serie?.equipamento ?? null, serie?.sensor ?? null, etagEnviado)
      .subscribe({
        next: res => {
          // Descarta respostas atrasadas de outro sensor ou de consultas superadas.
          if (versaoRequisicao !== this.versaoLeitura || chaveSolicitada !== this.serieSelecionada()) return;

          this.erro.set(null);
          const tag = res.headers.get('ETag');
          if (tag && tag === this.etag && !forcar) return;
          this.etag = tag;

          const painel = res.body;
          if (!painel) return;

          const serieAtendida =
            painel.equipamentoSelecionado != null && painel.sensorSelecionado != null
              ? chaveSerie({ equipamento: painel.equipamentoSelecionado, sensor: painel.sensorSelecionado })
              : null;

          if (serieAtendida && serieAtendida !== chaveSolicitada) {
            const solicitadoExiste = painel.resumoSensores.some(s => chaveSerie(s) === chaveSolicitada);
            if (solicitadoExiste) return;
            this.serieSelecionada.set(serieAtendida);
          }

          this.totalRegistros.set(painel.totalRegistros);
          this.resumoSensores.set(painel.resumoSensores);
          this.ultimosRegistros.set(painel.ultimosRegistros);
          this.dadosGrafico.set(painel.serieGrafico);
        },
        error: (err) => {
          if (versaoRequisicao !== this.versaoLeitura || chaveSolicitada !== this.serieSelecionada()) return;
          if (err.status === 401) {
            this.tratarSessaoExpirada();
            return;
          }
          // HttpClient entrega respostas 304 sem corpo pelo canal de erro.
          if (err.status === 304) {
            this.erro.set(null);
            return;
          }
          if (err.status === 404) {
            this.etag = null;
            this.limparEstadoLeituras();
            this.erro.set('Aguardando primeira geração do arquivo dados_campo.parquet...');
          } else {
            this.erro.set('Erro ao comunicar com a API .NET.');
          }
        }
      });
  }

  private atualizarStatus(res: StatusSimulacao): void {
    this.falhaApi.set(false);
    if (res.ativa) this.avisoLimpeza.set(null);
    this.status.set(res);
    this.segundosRestantes.set(res.segundosRestantes);
  }

  sincronizarStatus(): void {
    if (this.consultando || this.processandoAcao()) return;
    this.consultando = true;
    const versao = this.versao;
    this.telemetria.obterStatus().subscribe({
      next: res => {
        this.consultando = false;
        if (versao === this.versao) this.atualizarStatus(res);
      },
      error: err => {
        this.consultando = false;
        if (versao !== this.versao) return;
        if (err?.status === 401) {
          this.tratarSessaoExpirada();
          return;
        }
        this.falhaApi.set(true);
        this.status.set(null);
        this.segundosRestantes.set(0);
      }
    });
  }

  executar(acao: 'iniciar' | 'parar'): void {
    this.versao++;
    this.avisoLimpeza.set(null);
    this.processandoAcao.set(true);
    this.telemetria.executarAcao(acao).subscribe({
      next: res => {
        this.atualizarStatus(res);
        this.processandoAcao.set(false);
      },
      error: err => {
        this.processandoAcao.set(false);
        if (err?.status === 401) {
          this.tratarSessaoExpirada();
          return;
        }
        if (err?.status === 403) {
          this.avisoLimpeza.set(
            err?.error?.mensagem ?? 'Ação não permitida para o perfil Visitante. Entre como Operador para controlar a simulação.'
          );
          return;
        }
        this.sincronizarStatus();
      }
    });
  }

  limparDados(): void {
    this.versao++;
    this.versaoLeitura++;
    this.avisoLimpeza.set(null);
    this.processandoAcao.set(true);
    this.telemetria.limparDados().subscribe({
      next: () => {
        this.leitura?.unsubscribe();
        this.etag = null;
        this.limparEstadoLeituras();
        this.erro.set('Base limpa. Clique em "Iniciar Simulação" para gerar novos dados.');
        this.processandoAcao.set(false);
        this.sincronizarStatus();
      },
      error: err => {
        if (err?.status === 401) {
          this.processandoAcao.set(false);
          this.tratarSessaoExpirada();
          return;
        }
        if (err?.status === 403) {
          this.avisoLimpeza.set(
            err?.error?.mensagem ?? 'Ação não permitida para o perfil Visitante. Entre como Operador para limpar os dados.'
          );
          this.processandoAcao.set(false);
          return;
        }
        const respostaIncerta = err?.name === 'TimeoutError' || err?.status === 0;
        this.avisoLimpeza.set(
          err?.status === 409
            ? 'ETL ocupado. Os dados foram preservados. Tente limpar novamente após o processamento.'
            : respostaIncerta
              ? 'Tempo esgotado ao confirmar a limpeza. Os dados exibidos foram preservados enquanto o painel sincroniza o estado atual.'
              : err?.error?.mensagem ?? 'Não foi possível confirmar a limpeza. Os dados exibidos foram preservados.'
        );
        this.processandoAcao.set(false);
        this.sincronizarStatus();
        if (respostaIncerta) {
          this.buscarDados(true);
        }
      }
    });
  }
}
