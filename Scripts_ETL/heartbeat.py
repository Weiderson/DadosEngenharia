"""Sinais de vida, travas com prazo, encerramento seguro e horário compartilhados pelos serviços Python."""
from contextlib import contextmanager
from datetime import datetime
import os
from pathlib import Path
import signal
import threading
import time
from zoneinfo import ZoneInfo

dados = Path(os.getenv("DADOS_PASTA_BASE") or Path(__file__).resolve().parents[1] / "DadosEngenharia.Server" / "Dados").resolve()
dados.mkdir(parents=True, exist_ok=True)
flag = dados / "simulacao.ativa"
coletor = dados / "coletor.online"
processador = dados / "processador.online"
intervalo = 2
tolerancia = 10
TIMEOUT_TRAVA_SEGUNDOS = 10.0
INTERVALO_TENTATIVA_TRAVA = 0.02

_evento_parada = threading.Event()


def registrar_sinais_encerramento():
    """Trata SIGTERM e SIGINT para encerrar o ciclo com segurança e remover o heartbeat."""
    def _tratar_sinal(_signum, _frame):
        _evento_parada.set()

    signal.signal(signal.SIGINT, _tratar_sinal)
    if hasattr(signal, "SIGTERM"):
        signal.signal(signal.SIGTERM, _tratar_sinal)


def aguardar(segundos):
    """Espera interrompível por sinal de encerramento ou arquivo de parada."""
    fim = time.monotonic() + max(0.0, float(segundos))
    while not parada_solicitada():
        restante = fim - time.monotonic()
        if restante <= 0:
            break
        _evento_parada.wait(min(restante, 0.25))


def _obter_fuso():
    nome = (os.getenv("DADOS_FUSO_HORARIO") or "").strip()
    return ZoneInfo(nome) if nome else None


def agora_local():
    """Retorna o instante atual sem tzinfo para preservar compatibilidade com TXT/Parquet.

    Quando DADOS_FUSO_HORARIO (ex.: America/Sao_Paulo ou UTC) estiver definido, usa esse
    fuso explicitamente; caso contrário usa o horário local do sistema operacional.
    """
    fuso = _obter_fuso()
    if fuso is not None:
        return datetime.now(fuso).replace(tzinfo=None)
    return datetime.now()


def descricao_fuso():
    """Descreve o fuso/offset ativo para diagnóstico em logs Windows e Linux."""
    fuso = _obter_fuso()
    instante = datetime.now(fuso) if fuso is not None else datetime.now().astimezone()
    nome = str(fuso) if fuso is not None else (instante.tzname() or "local")
    return f"{nome} (UTC{instante.strftime('%z')})"


def _tentar_bloquear(arquivo):
    if os.name == "nt":
        import msvcrt
        arquivo.seek(0)
        msvcrt.locking(arquivo.fileno(), msvcrt.LK_NBLCK, 1)
    else:
        import fcntl
        fcntl.lockf(arquivo, fcntl.LOCK_EX | fcntl.LOCK_NB, 1, 0, os.SEEK_SET)


@contextmanager
def trava(nome=".simulacao.lock", timeout=TIMEOUT_TRAVA_SEGUNDOS):
    # Mesmo byte de FileStream.Lock (0, 1). Prazo explícito alinha Windows e Linux ao C# (10 s).
    # Fechar o arquivo libera a trava no SO sem apagar o arquivo de trava.
    with (dados / nome).open("a+b") as arquivo:
        prazo = time.monotonic() + max(0.0, float(timeout))
        while True:
            try:
                _tentar_bloquear(arquivo)
                break
            except OSError as exc:
                if time.monotonic() >= prazo:
                    raise TimeoutError(f"Tempo esgotado ({timeout:g}s) ao aguardar trava {nome}.") from exc
                time.sleep(INTERVALO_TENTATIVA_TRAVA)
        yield


def online(arquivo, limite=tolerancia):
    try:
        return time.time() - arquivo.stat().st_mtime <= limite
    except FileNotFoundError:
        return False


def atualizar(arquivo):
    # Apenas a API altera a sessão e preserva o tempo restante durante a pausa.
    arquivo.touch()


def encerrar(arquivo):
    with trava():
        arquivo.unlink(missing_ok=True)


def parada_solicitada():
    if _evento_parada.is_set():
        return True
    # Somente processos iniciados pelo gerenciador recebem este caminho.
    caminho = os.getenv("DADOS_CONTROLE_PARAR")
    return bool(caminho and Path(caminho).exists())
