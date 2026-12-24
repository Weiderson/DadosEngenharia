import { HttpClient, HttpParams, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { PainelTelemetria, RegistroParquet, StatusSimulacao } from './telemetria.model';

@Injectable({ providedIn: 'root' })
export class TelemetriaService {
  private http = inject(HttpClient);

  obterPainel(
    equipamento: string | null,
    sensor: string | null,
    etag: string | null
  ): Observable<HttpResponse<PainelTelemetria>> {
    let params = new HttpParams();
    if (equipamento) params = params.set('equipamento', equipamento);
    if (sensor) params = params.set('sensor', sensor);

    return this.http.get<PainelTelemetria>('/api/registrosparquet/painel', {
      observe: 'response',
      params,
      headers: etag ? { 'If-None-Match': etag } : undefined,
      timeout: 10000
    });
  }

  obterRegistros(etag: string | null): Observable<HttpResponse<RegistroParquet[]>> {
    return this.http.get<RegistroParquet[]>('/api/registrosparquet', {
      observe: 'response',
      headers: etag ? { 'If-None-Match': etag } : undefined,
      timeout: 10000
    });
  }

  obterStatus(): Observable<StatusSimulacao> {
    return this.http.get<StatusSimulacao>('/api/simulacao/status', { timeout: 4000 });
  }

  executarAcao(acao: 'iniciar' | 'parar'): Observable<StatusSimulacao> {
    return this.http.post<StatusSimulacao>('/api/simulacao/' + acao, {}, { timeout: 5000 });
  }

  limparDados(): Observable<unknown> {
    return this.http.post('/api/simulacao/limpar', {}, { timeout: 10000 });
  }
}
