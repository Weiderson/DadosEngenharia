import { Component, ElementRef, OnDestroy, computed, effect, input, output, viewChild } from '@angular/core';
import {
  CategoryScale,
  Chart,
  Filler,
  Legend,
  LineController,
  LineElement,
  LinearScale,
  PointElement,
  Tooltip
} from 'chart.js';
import { RegistroParquet, chaveSerie, formatarMedicao } from './telemetria.model';

Chart.register(
  LineController,
  LineElement,
  PointElement,
  LinearScale,
  CategoryScale,
  Filler,
  Tooltip,
  Legend
);

@Component({
  selector: 'app-grafico-telemetria',
  templateUrl: './grafico-telemetria.html',
  styleUrl: './grafico-telemetria.css',
  standalone: true
})
export class GraficoTelemetria implements OnDestroy {
  private static proximoId = 0;

  resumoSensores = input.required<RegistroParquet[]>();
  serieSelecionada = input.required<string>();
  pontos = input.required<RegistroParquet[]>();
  serieAlterada = output<string>();

  readonly seletorId = `seletor-sensor-${++GraficoTelemetria.proximoId}`;
  canvasGrafico = viewChild<ElementRef<HTMLCanvasElement>>('canvasGrafico');

  private graficoInstancia: Chart<'line', (number | null)[], string> | null = null;
  private pontosRenderizados: RegistroParquet[] = [];

  readonly chaveSerie = chaveSerie;
  readonly formatarMedicao = formatarMedicao;

  ultimaLeitura = computed(() => {
    const lista = this.pontos();
    return lista[lista.length - 1] ?? null;
  });

  constructor() {
    effect(() => {
      const canvasRef = this.canvasGrafico();
      const pontos = this.pontos();
      this.pontosRenderizados = pontos;

      if (!canvasRef || pontos.length === 0) {
        this.destruirGrafico();
        return;
      }

      const labels = pontos.map(p => {
        const dt = new Date(p.dataHora);
        return dt.toLocaleTimeString('pt-BR', { hour: '2-digit', minute: '2-digit', second: '2-digit' });
      });
      const valores = pontos.map(p => (p.valor != null && Number.isFinite(p.valor) ? p.valor : null));
      const referencias = pontos.map(p => (p.valorReferencia != null && Number.isFinite(p.valorReferencia) ? p.valorReferencia : null));
      const unidade = pontos[pontos.length - 1].unidade;
      const tituloSerie = `Medição (${unidade})`;

      if (!this.graficoInstancia) {
        this.graficoInstancia = new Chart<'line', (number | null)[], string>(canvasRef.nativeElement, {
          type: 'line',
          data: {
            labels,
            datasets: [{
              label: tituloSerie,
              data: valores,
              borderColor: '#38bdf8',
              backgroundColor: 'rgba(56, 189, 248, 0.15)',
              borderWidth: 2.5,
              pointRadius: 3.5,
              pointBackgroundColor: '#38bdf8',
              tension: 0.35,
              fill: true,
              spanGaps: false,
              order: 1
            }, {
              label: `Referência (${unidade})`,
              data: referencias,
              borderColor: '#f59e0b',
              backgroundColor: '#f59e0b',
              borderWidth: 2,
              borderDash: [6, 4],
              pointRadius: 2,
              tension: 0,
              fill: false,
              spanGaps: false,
              order: 0
            }]
          },
          options: {
            locale: 'pt-BR',
            responsive: true,
            maintainAspectRatio: false,
            animation: false,
            plugins: {
              legend: {
                position: 'top',
                align: 'start',
                onClick: () => {},
                labels: {
                  color: '#e2e8f0',
                  boxWidth: 20,
                  padding: 12,
                  font: { size: 12 }
                }
              },
              tooltip: {
                mode: 'index',
                intersect: false,
                filter: (_item, index) => index === 0,
                callbacks: {
                  label: item => {
                    const p = this.pontosRenderizados[item.dataIndex];
                    return p ? `Medição: ${formatarMedicao(p.valor, p.unidade)}` : '';
                  },
                  afterBody: items => {
                    const item = items[0];
                    if (!item) return [];
                    const p = this.pontosRenderizados[item.dataIndex];
                    if (!p) return [];

                    return [
                      `Referência: ${formatarMedicao(p.valorReferencia, p.unidade)}`,
                      `Desvio: ${formatarMedicao(p.desvioReferencia, p.unidade, true)}`
                    ];
                  }
                }
              }
            },
            scales: {
              x: {
                ticks: { color: '#94a3b8', maxRotation: 0 },
                grid: { color: 'rgba(51, 65, 85, 0.4)' }
              },
              y: {
                ticks: { color: '#94a3b8' },
                grid: { color: 'rgba(51, 65, 85, 0.4)' }
              }
            }
          }
        });
      } else {
        this.graficoInstancia.data.labels = labels;
        this.graficoInstancia.data.datasets[0].label = tituloSerie;
        this.graficoInstancia.data.datasets[0].data = valores;
        this.graficoInstancia.data.datasets[1].label = `Referência (${unidade})`;
        this.graficoInstancia.data.datasets[1].data = referencias;
        this.graficoInstancia.update();
      }
    });
  }

  selecionar(chave: string): void {
    this.serieAlterada.emit(chave);
  }

  ngOnDestroy(): void {
    this.destruirGrafico();
  }

  private destruirGrafico(): void {
    this.graficoInstancia?.destroy();
    this.graficoInstancia = null;
  }
}
