import os
from pathlib import Path
import subprocess
import sys
import time

import heartbeat as hb

scripts = Path(__file__).resolve().parent
controle = scripts / ".controle"
servicos = {
    "coletor": ("coletor_dados.py", hb.coletor),
    "etl": ("processar_dados_campo.py", hb.processador),
}


def main():
    gerente = controle / "gerenciador"
    with hb.trava():
        if hb.online(gerente) or any(hb.online(arq) for arq in
                                     (hb.coletor, hb.processador, hb.dados / "servico.online")):
            sys.exit("Servico ativo. Se acabou de fechar, aguarde 10 segundos.")
        controle.mkdir(exist_ok=True)
        processos = {}
        for nome in servicos:
            for sufixo in ("parar", "ativo", "parado"):
                (controle / f"{nome}.{sufixo}").unlink(missing_ok=True)
        gerente.touch()
    try:
        print("Ctrl+C encerra ambos. Use controlar.ps1 em outro terminal para testes.")
        while True:
            gerente.touch()
            for nome, (arquivo, sinal) in servicos.items():
                pausa = controle / f"{nome}.parar"
                ativo = controle / f"{nome}.ativo"
                parado = controle / f"{nome}.parado"
                proc = processos.get(nome)
                if proc is not None and proc.poll() is not None:
                    del processos[nome]
                    hb.encerrar(sinal)
                    if proc.returncode:
                        # Evita reinicios infinitos se a configuracao estiver invalida.
                        pausa.touch()
                    ativo.unlink(missing_ok=True)
                    print(f"{nome} encerrado (codigo {proc.returncode}).")
                    proc = None
                if proc is None and pausa.exists():
                    if not parado.exists():
                        parado.touch()
                elif proc is None:
                    parado.unlink(missing_ok=True)
                    processos[nome] = subprocess.Popen(
                        [sys.executable, "-u", arquivo], cwd=scripts,
                        env=dict(os.environ, DADOS_CONTROLE_PARAR=str(pausa))
                    )
                elif pausa.exists() or not hb.online(sinal):
                    ativo.unlink(missing_ok=True)
                elif not ativo.exists():
                    ativo.touch()
            time.sleep(0.25)
    except KeyboardInterrupt:
        print("Encerrando os servicos...")
    finally:
        gerente.unlink(missing_ok=True)
        for nome, proc in processos.items():
            try:
                proc.wait(timeout=2)
            except subprocess.TimeoutExpired:
                proc.terminate()
                proc.wait()
            hb.encerrar(servicos[nome][1])
            (controle / f"{nome}.ativo").unlink(missing_ok=True)


if __name__ == "__main__":
    main()
