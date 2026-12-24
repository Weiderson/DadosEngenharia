export interface RegistroParquet {
  id: number;
  dataHora: string;
  equipamento: string;
  sensor: string;
  grandeza: string;
  unidade: string;
  valor: number | null;
  valorReferencia?: number | null;
  desvioReferencia?: number | null;
}

export interface StatusSimulacao {
  coletorOnline: boolean;
  processadorOnline: boolean;
  servicoOnline: boolean;
  estado: 'emExecucao' | 'pausadaPorFalha' | 'parada' | 'concluida';
  ativa: boolean;
  segundosRestantes: number;
  mensagem: string;
}

export interface PainelTelemetria {
  totalRegistros: number;
  resumoSensores: RegistroParquet[];
  ultimosRegistros: RegistroParquet[];
  equipamentoSelecionado: string | null;
  sensorSelecionado: string | null;
  serieGrafico: RegistroParquet[];
}

export function chaveSerie(item: Pick<RegistroParquet, 'equipamento' | 'sensor'>): string {
  return JSON.stringify([item.equipamento, item.sensor]);
}

export function decomporChaveSerie(chave: string): { equipamento: string; sensor: string } | null {
  try {
    const parsed = JSON.parse(chave);
    if (Array.isArray(parsed) && parsed.length === 2 &&
        typeof parsed[0] === 'string' && typeof parsed[1] === 'string') {
      return { equipamento: parsed[0], sensor: parsed[1] };
    }
  } catch {
    return null;
  }
  return null;
}

export function formatarNumero(
  valor: number | null | undefined,
  comSinal = false
): string {
  if (valor == null || !Number.isFinite(valor)) return '—';
  const normalizado = Object.is(valor, -0) ? 0 : valor;

  return normalizado.toLocaleString('pt-BR', {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
    signDisplay: comSinal ? 'exceptZero' : 'auto'
  });
}

export function formatarMedicao(
  valor: number | null | undefined,
  unidade: string,
  comSinal = false
): string {
  const numero = formatarNumero(valor, comSinal);
  return numero === '—' ? '—' : `${numero} ${unidade}`;
}
