[← Central de manuais](Manual/README.md)

# Arquitetura Frontend Angular & Controle de Simulação

*Fluxo de inicialização modular, reatividade com Angular Signals e sincronização em tempo real com o backend .NET.*

> **Documento histórico (fase inicial):** este guia registra a primeira versão do frontend (sessão de 180 s, `GET /api/registrosparquet` sem autenticação e componente único). A implementação atual usa sessão de 300 s com retomada automática, endpoint otimizado `/api/registrosparquet/painel`, autenticação por cookie + CSRF em memória, Chart.js tree-shaken e componentes desacoplados. Consulte [Guia 01 · Arquitetura](Manual/01-Arquitetura.md) e [Central de manuais](Manual/README.md).

## 1. Cadeia de Inicialização do Angular (NgModule)

Nos templates integrados do Visual Studio com módulos, a renderização da tela inicial segue esta sequência:

```mermaid
flowchart TD
    A["1. main.ts<br/>Ponto de entrada; carrega AppModule"] --> B["2. app-module.ts<br/>Registra HttpClient e define bootstrap: [App]"]
    B --> C["3. app.ts + app.html<br/>Substitui app-root e consome /api/* via proxy"]
```

## 2. Estratégia de Duplo Temporizador com Angular Signals

Para unir resposta visual instantânea na interface e consistência com o servidor, o componente utiliza dois ciclos paralelos:

| Ciclo | O que executa | Objetivo na Arquitetura |
| --- | --- | --- |
| **A cada 1 segundo** (`1000ms`) | `segundosRestantes.update(s => s - 1)` | Decrementa o cronômetro localmente via Signals, atualizando o relógio `MM:SS` e bloqueando botões automaticamente ao chegar em `00:00`. |
| **A cada 5 segundos** (`5000ms`) | `GET /api/registrosparquet` e `GET /api/simulacao/status` | Busca os novos registros consolidados pelo ETL Python no Parquet e ressincroniza o tempo exato com o arquivo `simulacao.ativa` no servidor. |

## 3. Controle de Simulação via Arquivo de Sinalização (Flag File)

Para permitir que visitantes iniciem ou parem a geração de dados no servidor sem conceder permissão de administrador (`sudo`) à aplicação web:

- **Botão Iniciar (`POST /api/simulacao/iniciar`):** O C# cria `Dados/simulacao.ativa`; o script Python detecta e inicia a gravação dos `.txt`.
- **Botão Parar (`POST /api/simulacao/parar`):** O C# apaga `Dados/simulacao.ativa`; o Python entra em repouso imediato.
- **Defesa em Profundidade (180s):** Tanto o C# quanto o Python verificam a idade do arquivo `simulacao.ativa`, encerrando a simulação automaticamente após 3 minutos para proteger o disco do servidor.

## 4. Código Completo do Componente (app.ts)

```typescript
import { Component, OnInit, OnDestroy, inject, signal, computed } from '@angular/core';
import { HttpClient } from '@angular/common/http';

export interface RegistroParquet {
  id: number;
  dataHora: string;
  equipamento: string;
  sensor: string;
  grandeza: string;
  unidade: string;
  valor: number;
}

export interface StatusSimulacao {
  ativa: boolean;
  segundosRestantes: number;
  mensagem: string;
}

@Component({
  selector: 'app-root',
  templateUrl: './app.html',
  standalone: false,
  styleUrl: './app.css'
})
export class App implements OnInit, OnDestroy {
  private http = inject(HttpClient);
  private timerRelogio: any;
  private timerDados: any;

  registros = signal<RegistroParquet[]>([]);
  segundosRestantes = signal<number>(0);
  processandoAcao = signal<boolean>(false);
  erro = signal<string | null>(null);

  simulacaoAtiva = computed(() => this.segundosRestantes() > 0);

  tempoFormatado = computed(() => {
    const total = this.segundosRestantes();
    const min = Math.floor(total / 60).toString().padStart(2, '0');
    const seg = (total % 60).toString().padStart(2, '0');
    return `${min}:${seg}`;
  });

  ultimosRegistros = computed(() =>
    [...this.registros()].sort((a, b) => b.id - a.id).slice(0, 15)
  );

  resumoSensores = computed(() => {
    const mapa = new Map<string, RegistroParquet>();
    for (const item of this.registros()) {
      const chave = `${item.equipamento}|${item.sensor}`;
      const existente = mapa.get(chave);
      if (!existente || item.id > existente.id) mapa.set(chave, item);
    }
    return Array.from(mapa.values()).sort((a, b) => a.equipamento.localeCompare(b.equipamento));
  });

  ngOnInit(): void {
    this.buscarDados();
    this.sincronizarStatus();

    this.timerRelogio = setInterval(() => {
      if (this.segundosRestantes() > 0) this.segundosRestantes.update(s => s - 1);
    }, 1000);

    this.timerDados = setInterval(() => {
      this.buscarDados();
      this.sincronizarStatus();
    }, 5000);
  }

  ngOnDestroy(): void {
    clearInterval(this.timerRelogio);
    clearInterval(this.timerDados);
  }

  buscarDados(): void {
    this.http.get<RegistroParquet[]>('/api/registrosparquet').subscribe({
      next: (dados) => { this.registros.set(dados); this.erro.set(null); },
      error: (err) => this.erro.set(err.status === 404
        ? 'Aguardando primeira geração do arquivo dados_campo.parquet...'
        : 'Erro ao comunicar com a API .NET.')
    });
  }

  sincronizarStatus(): void {
    this.http.get<StatusSimulacao>('/api/simulacao/status').subscribe({
      next: (res) => this.segundosRestantes.set(res.segundosRestantes)
    });
  }

  iniciarSimulacao(): void {
    this.processandoAcao.set(true);
    this.http.post<StatusSimulacao>('/api/simulacao/iniciar', {}).subscribe({
      next: (res) => { this.segundosRestantes.set(res.segundosRestantes); this.processandoAcao.set(false); },
      error: () => this.processandoAcao.set(false)
    });
  }

  pararSimulacao(): void {
    this.processandoAcao.set(true);
    this.http.post<StatusSimulacao>('/api/simulacao/parar', {}).subscribe({
      next: () => { this.segundosRestantes.set(0); this.processandoAcao.set(false); },
      error: () => this.processandoAcao.set(false)
    });
  }
}
```
