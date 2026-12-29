"""Suíte completa de validação Docker Linux (Etapa 6 · I-01 e B-06).

Executa o stack completo do DadosEngenharia em um projeto Docker Compose isolado
(`dadosengenharia_teste`), com portas, rede, volumes e credenciais exclusivos de teste,
sem tocar containers, redes, imagens ou volumes de outros projetos no mesmo host.

Uso:
    python tests/teste_docker_linux.py
    python tests/teste_docker_linux.py --pular-300s   # modo rápido para depuração (a validação oficial roda os 300s reais)
"""
from datetime import datetime, timedelta, timezone
from http.client import HTTPConnection, HTTPSConnection
import ipaddress
import json
import os
from pathlib import Path
import secrets
import socket
import ssl
import subprocess
import sys
import tempfile
import threading
import time
from urllib.request import HTTPCookieProcessor, HTTPSHandler, build_opener

FUSO_SP_HOST = timezone(timedelta(hours=-3))

sys.path.insert(0, str(Path(__file__).resolve().parent))
from _auth_helper import (
    ClienteAutenticado,
    SENHA_OPERADOR,
    SENHA_VISITANTE,
    USUARIO_OPERADOR,
    USUARIO_VISITANTE,
    env_usuarios_teste,
)
from _comparacao import assert_medicao_proxima, validar_limites_comparacao_float

ROOT = Path(__file__).resolve().parents[1]
PROJETO = "dadosengenharia_teste"
HTTP_PORT = 18480
HTTPS_PORT = 18443
CAMINHO_CA_INTERNA_CADDY = "/data/caddy/pki/authorities/local/root.crt"


class ClienteHttpsConfiavel(ClienteAutenticado):
    """Cliente HTTPS validado pela CA interna temporária do Caddy com cookies e CSRF."""

    def __init__(self, base_url: str, ssl_context: ssl.SSLContext):
        super().__init__(base_url)
        self.ctx = ssl_context
        self.opener = build_opener(
            HTTPSHandler(context=self.ctx),
            HTTPCookieProcessor(self.cookies),
        )


def listar_subredes_docker(ignorar_prefixo: str = "") -> list[ipaddress.IPv4Network]:
    """Lê as sub-redes IPv4 atualmente alocadas nas redes Docker existentes no host."""
    ids = run(["docker", "network", "ls", "-q"]).stdout.split()
    if not ids:
        return []
    out = run([
        "docker", "network", "inspect",
        "--format", "{{.Name}}|{{range .IPAM.Config}}{{.Subnet}} {{end}}",
        *ids,
    ]).stdout.splitlines()
    subredes: list[ipaddress.IPv4Network] = []
    for linha in out:
        if "|" not in linha:
            continue
        nome, blocos = linha.split("|", 1)
        if ignorar_prefixo and nome.startswith(ignorar_prefixo):
            continue
        for cidr in blocos.split():
            try:
                rede = ipaddress.ip_network(cidr, strict=False)
                if isinstance(rede, ipaddress.IPv4Network):
                    subredes.append(rede)
            except ValueError:
                continue
    return subredes


def limpar_redes_probe_orfas() -> None:
    """Remove apenas redes transitórias de sonda criadas por este projeto de teste."""
    prefixo = f"{PROJETO}_probe_"
    nomes = run(["docker", "network", "ls", "--format", "{{.Name}}"], check=False).stdout.splitlines()
    for nome in nomes:
        if nome.startswith(prefixo):
            run(["docker", "network", "rm", nome], check=False)


def selecionar_subrede_teste(
    excluir: set[str] | None = None,
    override_cidr: str | None = None,
) -> str:
    """Resolve uma sub-rede /24 privada sem conflito com redes Docker ativas.

    Aceita sobrescrita via DADOS_PROXY_SUBNET (ou override_cidr); quando ausente, solicita uma
    alocação dinâmica ao IPAM do Docker em rede transitória com sufixo aleatório (removida em
    finally), filtra blocos /24 já ocupados ou previamente tentados e escolhe aleatoriamente um
    bloco /24 livre para reduzir colisão entre execuções simultâneas.
    """
    existentes = listar_subredes_docker(ignorar_prefixo=PROJETO)
    excluidas = {ipaddress.ip_network(c, strict=False) for c in (excluir or set())}
    override = (
        (os.environ.get("DADOS_PROXY_SUBNET") if override_cidr is None else override_cidr) or ""
    ).strip()
    if override:
        rede = ipaddress.ip_network(override, strict=False)
        if not isinstance(rede, ipaddress.IPv4Network) or not rede.is_private:
            raise ValueError(f"DADOS_PROXY_SUBNET deve ser uma sub-rede IPv4 privada válida: {override!r}")
        for ativa in existentes:
            if rede.overlaps(ativa):
                raise RuntimeError(f"DADOS_PROXY_SUBNET {rede} conflita com rede Docker existente {ativa}")
        return str(rede)

    rede_probe = f"{PROJETO}_probe_{os.getpid()}_{secrets.token_hex(4)}"
    run(["docker", "network", "create", "--driver", "bridge", rede_probe])
    try:
        cidr = run([
            "docker", "network", "inspect",
            "--format", "{{(index .IPAM.Config 0).Subnet}}",
            rede_probe,
        ]).stdout.strip()
    finally:
        run(["docker", "network", "rm", rede_probe], check=False)

    if not cidr:
        raise RuntimeError("Docker IPAM não retornou sub-rede ao alocar rede transitória de teste.")

    alocada = ipaddress.ip_network(cidr, strict=False)
    if not isinstance(alocada, ipaddress.IPv4Network):
        raise RuntimeError(f"Sub-rede inesperada retornada pelo Docker IPAM: {cidr!r}")

    candidatas = [alocada] if alocada.prefixlen >= 24 else list(alocada.subnets(new_prefix=24))
    livres = [
        c for c in candidatas
        if not any(c.overlaps(ativa) for ativa in existentes)
        and not any(c.overlaps(ant) for ant in excluidas)
    ]
    if not livres:
        raise RuntimeError(f"Nenhuma sub-rede /24 livre encontrada em {alocada} sem conflito com {existentes}")
    return str(secrets.choice(livres))


def subir_compose_com_subrede_dinamica(env_base: dict, max_tentativas: int = 3) -> tuple[dict, str]:
    """Sobe o stack isolado alocando sub-rede /24 livre e tratando corrida rara de sobreposição IPAM."""
    override_manual = bool((os.environ.get("DADOS_PROXY_SUBNET") or "").strip())
    tentadas: set[str] = set()
    ultimo_erro = ""
    for tentativa in range(1, max_tentativas + 1):
        subrede = selecionar_subrede_teste(excluir=tentadas)
        env = dict(env_base, DADOS_PROXY_SUBNET=subrede)
        print(f"0. Sub-rede isolada alocada para homologação (tentativa {tentativa}/{max_tentativas}): {subrede}")
        res = compose(["up", "-d"], env=env, check=False, timeout=180)
        if res.returncode == 0:
            return env, subrede
        ultimo_erro = f"STDOUT:\n{res.stdout}\nSTDERR:\n{res.stderr}"
        sobreposicao = "pool overlaps" in res.stderr.lower() or "overlaps with other" in res.stderr.lower()
        compose(["down", "-v"], env=env, check=False, timeout=60)
        if override_manual or not sobreposicao or tentativa == max_tentativas:
            raise RuntimeError(f"Falha ao iniciar compose na sub-rede {subrede}:\n{ultimo_erro}")
        tentadas.add(subrede)
    raise RuntimeError(f"Não foi possível alocar sub-rede livre após {max_tentativas} tentativas:\n{ultimo_erro}")


def validar_selecao_subrede_dinamica() -> None:
    """Valida alocação dinâmica /24, rejeição de CIDR inválido/conflitante, exclusão e limpeza de sondas."""
    sub1 = selecionar_subrede_teste(override_cidr="")
    rede1 = ipaddress.ip_network(sub1, strict=False)
    assert isinstance(rede1, ipaddress.IPv4Network) and rede1.is_private and rede1.prefixlen >= 24, sub1

    # Exclusão de sub-rede previamente tentada força outra escolha livre
    sub2 = selecionar_subrede_teste(excluir={sub1}, override_cidr="")
    assert sub2 != sub1, (sub1, sub2)

    # CIDR malformado deve ser rejeitado
    try:
        selecionar_subrede_teste(override_cidr="cidr-invalido")
        raise AssertionError("CIDR inválido deveria ter sido rejeitado.")
    except ValueError:
        pass

    # Conflito com rede Docker já ativa no host deve ser detectado
    existentes = listar_subredes_docker(ignorar_prefixo=PROJETO)
    if existentes:
        try:
            selecionar_subrede_teste(override_cidr=str(existentes[0]))
            raise AssertionError(f"Conflito com rede ativa {existentes[0]} deveria ter sido detectado.")
        except RuntimeError:
            pass

    # Nenhuma rede transitória de sonda pode permanecer órfã
    prefixo = f"{PROJETO}_probe_"
    ativas = [n for n in run(["docker", "network", "ls", "--format", "{{.Name}}"]).stdout.splitlines() if n.startswith(prefixo)]
    assert not ativas, f"Redes de sonda não foram limpas: {ativas}"


def extrair_ca_caddy(env: dict, destino_pem: Path, prazo_s: float = 30.0) -> Path:
    """Extrai somente o certificado público da CA interna do Caddy para pasta temporária."""
    def _ler_certificado():
        res = compose(["exec", "-T", "caddy", "cat", CAMINHO_CA_INTERNA_CADDY], env=env, check=False)
        conteudo = res.stdout.strip()
        if res.returncode == 0 and "-----BEGIN CERTIFICATE-----" in conteudo and "-----END CERTIFICATE-----" in conteudo:
            return conteudo
        return None

    pem = aguardar_condicao(_ler_certificado, "certificado raiz público da CA interna do Caddy", prazo_s=prazo_s)
    assert "PRIVATE KEY" not in pem, "Apenas o certificado público deve ser extraído da CA do Caddy."
    destino_pem.write_text(pem + "\n", encoding="utf-8")
    return destino_pem


def criar_contexto_tls_confiavel(ca_pem: Path) -> ssl.SSLContext:
    """Cria SSLContext com validação estrita de cadeia de certificação e hostname."""
    ctx = ssl.create_default_context(cafile=str(ca_pem))
    assert ctx.verify_mode == ssl.CERT_REQUIRED
    assert ctx.check_hostname is True
    return ctx


def gerar_certificados_teste_isolados(destino: Path) -> tuple[Path, Path, Path]:
    """Gera CA e certificado efêmero para 'DNS:localhost' usando OpenSSL da imagem ETL local.

    Todos os arquivos ficam restritos ao TemporaryDirectory da execução e são removidos ao final,
    sem tocar a chave privada do Caddy nem a confiança global do sistema operacional.
    """
    script = (
        "set -eu\n"
        "d=$(mktemp -d)\n"
        "trap 'rm -rf \"$d\"' EXIT\n"
        "openssl req -x509 -newkey rsa:2048 -nodes -days 1 "
        "-keyout \"$d/ca.key\" -out \"$d/ca.crt\" "
        "-subj '/CN=DadosEngenharia-CA-Teste' "
        "-addext 'basicConstraints=critical,CA:TRUE' "
        "-addext 'keyUsage=critical,keyCertSign,cRLSign' >/dev/null 2>&1\n"
        "openssl req -newkey rsa:2048 -nodes "
        "-keyout \"$d/srv.key\" -out \"$d/srv.csr\" "
        "-subj '/CN=localhost' >/dev/null 2>&1\n"
        "printf 'subjectAltName=DNS:localhost\\nbasicConstraints=CA:FALSE\\n"
        "keyUsage=digitalSignature\\nextendedKeyUsage=serverAuth\\n' > \"$d/ext.cnf\"\n"
        "openssl x509 -req -in \"$d/srv.csr\" -CA \"$d/ca.crt\" -CAkey \"$d/ca.key\" -CAcreateserial "
        "-out \"$d/srv.crt\" -days 1 -extfile \"$d/ext.cnf\" >/dev/null 2>&1\n"
        "echo '===CA_CRT==='; cat \"$d/ca.crt\"\n"
        "echo '===SRV_CRT==='; cat \"$d/srv.crt\"\n"
        "echo '===SRV_KEY==='; cat \"$d/srv.key\"\n"
    )
    res = run(["docker", "run", "--rm", "--entrypoint", "sh", "dadosengenharia-etl:local", "-c", script], timeout=30)
    partes: dict[str, list[str]] = {}
    atual = None
    for linha in res.stdout.splitlines():
        if linha in ("===CA_CRT===", "===SRV_CRT===", "===SRV_KEY==="):
            atual = linha
            partes[atual] = []
        elif atual is not None:
            partes[atual].append(linha)

    ca_crt = destino / "teste_ca.pem"
    srv_crt = destino / "teste_srv.pem"
    srv_key = destino / "teste_srv.key"
    ca_crt.write_text("\n".join(partes["===CA_CRT==="]) + "\n", encoding="utf-8")
    srv_crt.write_text("\n".join(partes["===SRV_CRT==="]) + "\n", encoding="utf-8")
    srv_key.write_text("\n".join(partes["===SRV_KEY==="]) + "\n", encoding="utf-8")
    return ca_crt, srv_crt, srv_key


def validar_verificacao_cliente_tls_isolada(tmp_dir: Path) -> None:
    """Comprova isoladamente e de forma determinística a validação TLS executada pelo cliente Python.

    Um servidor TLS local efêmero apresenta um certificado válido para DNS:localhost assinado por
    uma CA de teste temporária, comprovando separadamente os três cenários exigidos no cliente:
      1. Certificado confiável + hostname correto ('localhost'): aceito.
      2. Certificado não confiável (CA ausente no trust store): rejeitado com SSLCertVerificationError
         por erro de cadeia/emissor (verify_code != 62).
      3. Certificado confiável + hostname incompatível: rejeitado pelo CLIENTE com
         SSLCertVerificationError especificamente por hostname mismatch (verify_code == 62).
    """
    ca_crt, srv_crt, srv_key = gerar_certificados_teste_isolados(tmp_dir)
    ctx_srv = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    ctx_srv.minimum_version = ssl.TLSVersion.TLSv1_2
    ctx_srv.load_cert_chain(certfile=str(srv_crt), keyfile=str(srv_key))

    srv_sock = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    srv_sock.bind(("127.0.0.1", 0))
    srv_sock.listen(5)
    srv_sock.settimeout(10.0)
    porta = srv_sock.getsockname()[1]
    parar = threading.Event()

    def _servir():
        while not parar.is_set():
            try:
                conn, _ = srv_sock.accept()
            except OSError:
                break
            with conn:
                conn.settimeout(5.0)
                try:
                    with ctx_srv.wrap_socket(conn, server_side=True) as tls_conn:
                        tls_conn.sendall(b"TLS_OK")
                except OSError:
                    pass

    t_srv = threading.Thread(target=_servir, daemon=True)
    t_srv.start()
    try:
        ctx_confiavel = criar_contexto_tls_confiavel(ca_crt)

        # 1. Certificado confiável + hostname correto ('localhost') -> aceito
        with socket.create_connection(("127.0.0.1", porta), timeout=5) as s_ok:
            with ctx_confiavel.wrap_socket(s_ok, server_hostname="localhost") as tls_ok:
                assert tls_ok.recv(16) == b"TLS_OK"

        # 2. Certificado não confiável -> rejeitado com SSLCertVerificationError de CA/emissor
        ctx_padrao = ssl.create_default_context()
        erro_ca: ssl.SSLCertVerificationError | None = None
        try:
            with socket.create_connection(("127.0.0.1", porta), timeout=5) as s_ca:
                with ctx_padrao.wrap_socket(s_ca, server_hostname="localhost"):
                    raise AssertionError("Certificado não confiável deveria ter sido rejeitado.")
        except ssl.SSLCertVerificationError as exc:
            erro_ca = exc
        assert erro_ca is not None
        msg_ca = f"{erro_ca.verify_message} {erro_ca}".lower()
        assert erro_ca.verify_code != 62 and (
            "self-signed" in msg_ca or "local issuer" in msg_ca or "certificate verify failed" in msg_ca
        ), f"Causa inesperada para CA não confiável: code={erro_ca.verify_code}, msg={erro_ca!r}"

        # 3. Certificado confiável + hostname incompatível -> rejeitado pelo CLIENTE (verify_code 62)
        erro_host: ssl.SSLCertVerificationError | None = None
        try:
            with socket.create_connection(("127.0.0.1", porta), timeout=5) as s_host:
                with ctx_confiavel.wrap_socket(s_host, server_hostname="host-incompativel.dadosengenharia.invalid"):
                    raise AssertionError("Hostname incompatível deveria ter sido rejeitado pelo cliente.")
        except ssl.SSLCertVerificationError as exc:
            erro_host = exc
        assert erro_host is not None
        msg_host = f"{erro_host.verify_message} {erro_host}".lower()
        assert erro_host.verify_code == 62 and (
            "hostname mismatch" in msg_host or "doesn't match" in msg_host
        ), f"Esperado X509_V_ERR_HOSTNAME_MISMATCH (62), recebeu code={erro_host.verify_code}, msg={erro_host!r}"
    finally:
        parar.set()
        srv_sock.close()
        t_srv.join(timeout=5)


def validar_tls_caddy(porta_https: int, ctx_confiavel: ssl.SSLContext) -> None:
    """Comprova contra o Caddy real aceitação da CA interna para 'localhost' e rejeição de CA não confiável."""
    # 1. Certificado da CA interna do Caddy para 'localhost' deve ser aceito
    with socket.create_connection(("127.0.0.1", porta_https), timeout=10) as raw_sock:
        with ctx_confiavel.wrap_socket(raw_sock, server_hostname="localhost") as tls_sock:
            cert = tls_sock.getpeercert() or {}
            sans = cert.get("subjectAltName", ())
            assert ("DNS", "localhost") in sans, f"SAN esperado ausente no certificado do Caddy: {sans}"

    # 2. Sem a CA interna do Caddy (trust store padrão), o cliente deve rejeitar com SSLCertVerificationError
    ctx_padrao = ssl.create_default_context()
    erro_ca: ssl.SSLCertVerificationError | None = None
    try:
        with socket.create_connection(("127.0.0.1", porta_https), timeout=10) as raw_sock:
            with ctx_padrao.wrap_socket(raw_sock, server_hostname="localhost"):
                raise AssertionError("Conexão TLS com CA não confiável deveria ter sido rejeitada.")
    except ssl.SSLCertVerificationError as exc:
        erro_ca = exc
    assert erro_ca is not None and erro_ca.verify_code != 62, erro_ca


def run(cmd: list[str], env: dict | None = None, check: bool = True, timeout: int = 120) -> subprocess.CompletedProcess:
    res = subprocess.run(cmd, cwd=ROOT, env=env, capture_output=True, text=True, timeout=timeout)
    if check and res.returncode != 0:
        raise RuntimeError(f"Comando falhou ({res.returncode}): {' '.join(cmd)}\nSTDOUT:\n{res.stdout}\nSTDERR:\n{res.stderr}")
    return res


def compose(args: list[str], env: dict, check: bool = True, timeout: int = 180) -> subprocess.CompletedProcess:
    return run(["docker", "compose", "-p", PROJETO, *args], env=env, check=check, timeout=timeout)


def container_id(servico: str, env: dict) -> str:
    return compose(["ps", "-q", servico], env=env).stdout.strip()


def aguardar_saudaveis(servicos: list[str], env: dict, prazo_s: int = 90):
    limite = time.monotonic() + prazo_s
    while time.monotonic() < limite:
        ok = True
        estados = {}
        for svc in servicos:
            cid = container_id(svc, env)
            if not cid:
                ok = False
                estados[svc] = "ausente"
                continue
            ins = run(["docker", "inspect", "--format", "{{.State.Status}}|{{if .State.Health}}{{.State.Health.Status}}{{else}}none{{end}}", cid])
            status, health = ins.stdout.strip().split("|")
            estados[svc] = f"{status}/{health}"
            if status != "running" or health != "healthy":
                ok = False
        if ok:
            return estados
        time.sleep(1.5)
    raise TimeoutError(f"Containers não atingiram healthy em {prazo_s}s: {estados}")


def coletar_stats(servicos: list[str], env: dict) -> dict:
    cids = [container_id(s, env) for s in servicos]
    fmt = "{{.Name}}|{{.CPUPerc}}|{{.MemUsage}}|{{.MemPerc}}|{{.PIDs}}|{{.BlockIO}}|{{.NetIO}}"
    out = run(["docker", "stats", "--no-stream", "--format", fmt, *cids]).stdout.strip().splitlines()
    resultado = {}
    for linha in out:
        partes = linha.split("|")
        if len(partes) == 7:
            resultado[partes[0]] = {
                "cpu": partes[1],
                "mem_usage": partes[2],
                "mem_perc": partes[3],
                "pids": partes[4],
                "block_io": partes[5],
                "net_io": partes[6],
            }
    return resultado


def aguardar_condicao(fn, descricao: str, prazo_s: float = 30.0, passo_s: float = 0.5):
    fim = time.monotonic() + prazo_s
    ultimo = None
    while time.monotonic() < fim:
        ultimo = fn()
        if ultimo:
            return ultimo
        time.sleep(passo_s)
    raise AssertionError(f"Tempo esgotado aguardando: {descricao} (último={ultimo})")


def aguardar_status(cliente: ClienteHttpsConfiavel, predicado, descricao: str, prazo_s: float = 20.0):
    def _verificar():
        st, _, raw = cliente.request("GET", "/api/simulacao/status")
        if st != 200:
            return None
        dados = json.loads(raw)
        return dados if predicado(dados) else None

    return aguardar_condicao(_verificar, descricao, prazo_s=prazo_s)


def executar(rodar_300s: bool = True):
    validar_limites_comparacao_float()
    relatorio = {
        "inicio_sp": datetime.now(FUSO_SP_HOST).isoformat(timespec="seconds"),
        "projeto_compose": PROJETO,
        "imagens": {},
        "stats_repouso": {},
        "stats_carga": {},
        "disco": {},
        "sessao_300s": {},
    }

    with tempfile.TemporaryDirectory(prefix="dadoseng_docker_env_") as tmp:
        env_file = Path(tmp) / "teste.env"
        usuarios = env_usuarios_teste({
            "Autenticacao__ExpiracaoSessaoMinutos": "30",
            "Autenticacao__MaxTentativasLogin": "10",
            "Autenticacao__JanelaBloqueioMinutos": "1",
        })
        env_file.write_text(
            "\n".join(f"{k}={v}" for k, v in usuarios.items()) + "\n",
            encoding="utf-8",
        )

        env_base = dict(os.environ)
        env_base.update({
            "DADOS_ENV_FILE": str(env_file),
            "DADOS_HTTP_PORT": str(HTTP_PORT),
            "DADOS_HTTPS_PORT": str(HTTPS_PORT),
            "DADOS_CADDY_SITE": "localhost, 127.0.0.1",
            "DADOS_CADDY_TLS": "internal",
            "DADOS_ALLOWED_HOSTS": "localhost;127.0.0.1;[::1]",
        })
        env = dict(env_base)

        # Garante estado limpo do projeto isolado de teste antes das verificações
        compose(["down", "-v"], env=env_base, check=False)
        limpar_redes_probe_orfas()

        try:
            # A execução direta pode começar sem a imagem que a CI já constrói.
            imagem_etl = run(["docker", "image", "inspect", "dadosengenharia-etl:local"], check=False)
            if imagem_etl.returncode != 0:
                compose(["build", "etl"], env=env_base, timeout=600)

            validar_verificacao_cliente_tls_isolada(Path(tmp))
            print("OK validação TLS isolada no cliente: CA confiável+localhost aceito; CA não confiável rejeitada; hostname incompatível rejeitado (verify_code=62)")

            validar_selecao_subrede_dinamica()
            print("OK seleção dinâmica de sub-redes: /24 livre, exclusão em retentativa, rejeição de CIDR inválido/conflitante e zero redes órfãs")

            print("1. Subindo containers isolados (web, coletor, etl, caddy)...")
            env, subrede_teste = subir_compose_com_subrede_dinamica(env_base)
            relatorio["subrede_teste"] = subrede_teste
            estados = aguardar_saudaveis(["web", "coletor", "etl", "caddy"], env=env, prazo_s=90)
            print("OK todos os 4 containers healthy:", estados)

            # Tamanho das imagens construídas
            for img in ("dadosengenharia-web:local", "dadosengenharia-etl:local", "caddy:2-alpine"):
                sz = run(["docker", "image", "inspect", "--format", "{{.Size}}", img]).stdout.strip()
                relatorio["imagens"][img] = round(int(sz) / (1024 * 1024), 1)
            print("OK tamanho das imagens (MB):", relatorio["imagens"])

            # 2. Isolamento de rede/portas, usuário não-root, timezone e separação de volumes
            for svc in ("web", "coletor", "etl"):
                cid_s = container_id(svc, env)
                bindings = run(["docker", "inspect", "--format", "{{json .HostConfig.PortBindings}}", cid_s]).stdout.strip()
                assert bindings in ("{}", "null", ""), f"Serviço {svc} não deveria publicar porta no host: {bindings}"
            assert "127.0.0.1:" in compose(["port", "caddy", "443"], env=env).stdout
            assert "127.0.0.1:" in compose(["port", "caddy", "80"], env=env).stdout

            uid_web = compose(["exec", "-T", "web", "id", "-u"], env=env).stdout.strip()
            uid_col = compose(["exec", "-T", "coletor", "id", "-u"], env=env).stdout.strip()
            uid_etl = compose(["exec", "-T", "etl", "id", "-u"], env=env).stdout.strip()
            assert uid_web == uid_col == uid_etl == "1654", (uid_web, uid_col, uid_etl)

            # Sem ferramentas de compilação na imagem web
            assert compose(["exec", "-T", "web", "sh", "-c", "command -v node || command -v npm || true"], env=env).stdout.strip() == ""
            # Timezone America/Sao_Paulo em todos os serviços
            tz_web = compose(["exec", "-T", "web", "date", "+%Z%z"], env=env).stdout.strip()
            tz_etl = compose(["exec", "-T", "etl", "python", "-c", "import heartbeat as hb; print(hb.descricao_fuso())"], env=env).stdout.strip()
            assert "-0300" in tz_web and "America/Sao_Paulo" in tz_etl and "-0300" in tz_etl, (tz_web, tz_etl)

            # Volume de chaves Data Protection separado e inacessível aos serviços Python
            chaves_web = compose(["exec", "-T", "web", "ls", "-A", "/var/dados_engenharia_chaves"], env=env).stdout.strip()
            assert "key-" in chaves_web and ".xml" in chaves_web, f"Chave Data Protection ausente: {chaves_web}"
            assert compose(["exec", "-T", "etl", "sh", "-c", "test -e /var/dados_engenharia_chaves && echo EXISTE || echo ISOLADO"], env=env).stdout.strip() == "ISOLADO"
            assert compose(["exec", "-T", "coletor", "sh", "-c", "test -e /var/dados_engenharia_chaves && echo EXISTE || echo ISOLADO"], env=env).stdout.strip() == "ISOLADO"
            print(f"OK isolamento: UID={uid_web}, TZ={tz_etl}, sem exposição de API/Python, DataProtection isolado ({chaves_web})")

            # Métricas em repouso
            relatorio["stats_repouso"] = coletar_stats(["web", "coletor", "etl", "caddy"], env=env)
            print("OK stats em repouso:", json.dumps(relatorio["stats_repouso"], ensure_ascii=False))

            # 3. Caddy HTTP -> HTTPS 308 + SPA + segurança em produção
            conn_http = HTTPConnection("127.0.0.1", HTTP_PORT, timeout=10)
            try:
                conn_http.request("GET", "/", headers={"Host": "localhost"})
                r_redir = conn_http.getresponse()
                r_redir.read()
                assert r_redir.status in (301, 308), r_redir.status
                assert "https://" in (r_redir.getheader("Location") or "").lower()
            finally:
                conn_http.close()

            ca_caddy_pem = extrair_ca_caddy(env, Path(tmp) / "caddy_root_ca.pem")
            ctx_tls = criar_contexto_tls_confiavel(ca_caddy_pem)
            validar_tls_caddy(HTTPS_PORT, ctx_tls)
            print("OK validação TLS contra o Caddy: CA interna aceita para localhost e CA padrão não confiável rejeitada (SSLCertVerificationError)")

            base_https = f"https://localhost:{HTTPS_PORT}"
            vis = ClienteHttpsConfiavel(base_https, ctx_tls)
            # SPA estática na mesma origem
            st_idx, hdr_idx, raw_idx = vis.request("GET", "/")
            assert st_idx == 200 and b"DadosEngenharia" in raw_idx, (st_idx, raw_idx[:120])
            assert vis.request("GET", "/weiderson-perfil.webp")[0] == 200
            # Scalar indisponível em Production (retorna fallback SPA ou 404, nunca título Scalar)
            _, _, raw_sc = vis.request("GET", "/scalar/v1")
            assert b"Scalar API Reference" not in raw_sc

            # Cookies Secure + HttpOnly + SameSite=Strict via Caddy HTTPS real com validação TLS estrita
            conn_tls = HTTPSConnection("localhost", HTTPS_PORT, context=ctx_tls, timeout=10)
            try:
                conn_tls.request("GET", "/api/auth/csrf", headers={"Host": f"localhost:{HTTPS_PORT}"})
                r_c = conn_tls.getresponse()
                tok_c = json.loads(r_c.read())["token"]
                sc_1 = r_c.headers.get_all("Set-Cookie") or []
                assert any("DadosEngenharia.Antiforgery=" in c and "secure" in c.lower() and "httponly" in c.lower() and "samesite=strict" in c.lower() for c in sc_1), sc_1
                assert not any("XSRF-TOKEN=" in c for c in sc_1), sc_1
                ck_hdr = "; ".join(c.split(";", 1)[0] for c in sc_1)

                conn_tls.request(
                    "POST", "/api/auth/login",
                    body=json.dumps({"usuario": USUARIO_OPERADOR, "senha": SENHA_OPERADOR}).encode("utf-8"),
                    headers={
                        "Host": f"localhost:{HTTPS_PORT}",
                        "Content-Type": "application/json",
                        "Cookie": ck_hdr,
                        "X-XSRF-TOKEN": tok_c,
                    },
                )
                r_l = conn_tls.getresponse()
                r_l.read()
                assert r_l.status == 200, r_l.status
                sc_2 = r_l.headers.get_all("Set-Cookie") or []
                assert any("DadosEngenharia.Sessao=" in c and "secure" in c.lower() and "httponly" in c.lower() and "samesite=strict" in c.lower() for c in sc_2), sc_2
            finally:
                conn_tls.close()

            # Sem auth -> 401; Visitante -> 200 leitura / 403 operação; Operador -> 200 com CSRF / 400 sem CSRF
            assert vis.request("GET", "/api/simulacao/status")[0] == 401
            st_vl, _, raw_vl = vis.login(USUARIO_VISITANTE, SENHA_VISITANTE)
            assert st_vl == 200 and json.loads(raw_vl)["perfil"] == "Visitante"
            st_vs, _, raw_vs = vis.request("GET", "/api/simulacao/status")
            assert st_vs == 200 and json.loads(raw_vs)["servicoOnline"] is True
            for rota in ("/api/simulacao/iniciar", "/api/simulacao/parar", "/api/simulacao/limpar"):
                assert vis.request("POST", rota)[0] == 403
            assert vis.logout()[0] == 200
            assert vis.request("GET", "/api/simulacao/status")[0] == 401

            op = ClienteHttpsConfiavel(base_https, ctx_tls)
            assert op.login(USUARIO_OPERADOR, SENHA_OPERADOR)[0] == 200
            assert op.request("POST", "/api/simulacao/parar", enviar_csrf=False)[0] == 400
            assert op.request("POST", "/api/simulacao/parar")[0] == 200
            print("OK HTTPS via Caddy, SPA mesma origem, cookies Secure/HttpOnly/Strict, Visitante 403, Operador + CSRF")

            # 4. Compatibilidade real das travas Linux cross-container (.NET <-> Python) + timeout + HTTP 409
            # 4a. Container Python (etl) segura .processamento.lock -> API (.NET em web) tenta limpar -> HTTP 409!
            proc_lock = subprocess.Popen(
                [
                    "docker", "compose", "-p", PROJETO, "exec", "-T", "etl",
                    "python", "-c",
                    "import time, heartbeat as hb\n"
                    "with hb.trava('.processamento.lock'):\n"
                    "    print('LOCKED', flush=True)\n"
                    "    time.sleep(3.5)\n",
                ],
                cwd=ROOT, env=env, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True,
            )
            try:
                linha_lock = proc_lock.stdout.readline().strip()
                assert linha_lock == "LOCKED", f"Falha ao adquirir trava no etl: {linha_lock} / {proc_lock.stderr.read()}"
                st_409, _, raw_409 = op.request("POST", "/api/simulacao/limpar")
                assert st_409 == 409, f"Esperado 409 cross-container .NET×Python no Linux, recebeu {st_409}: {raw_409}"
            finally:
                proc_lock.wait(timeout=15)
            print("OK trava cross-container Linux (.NET FileStream.Lock <-> Python fcntl.lockf) retornou HTTP 409")

            # 4b. Timeout explícito de trava cross-container (coletor segura .simulacao.lock -> etl recebe TimeoutError)
            proc_sim_lock = subprocess.Popen(
                [
                    "docker", "compose", "-p", PROJETO, "exec", "-T", "coletor",
                    "python", "-c",
                    "import time, heartbeat as hb\n"
                    "with hb.trava('.simulacao.lock'):\n"
                    "    print('SIM_LOCKED', flush=True)\n"
                    "    time.sleep(2.5)\n",
                ],
                cwd=ROOT, env=env, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True,
            )
            try:
                assert proc_sim_lock.stdout.readline().strip() == "SIM_LOCKED"
                t0 = time.monotonic()
                res_to = compose([
                    "exec", "-T", "etl", "python", "-c",
                    "import heartbeat as hb\n"
                    "try:\n"
                    "    with hb.trava('.simulacao.lock', timeout=0.6):\n"
                    "        raise SystemExit(2)\n"
                    "except TimeoutError:\n"
                    "    print('TIMEOUT_OK')\n",
                ], env=env)
                dt_to = time.monotonic() - t0
                assert "TIMEOUT_OK" in res_to.stdout and dt_to >= 0.5, (res_to.stdout, dt_to)
            finally:
                proc_sim_lock.wait(timeout=15)
            print(f"OK timeout de trava cross-container Linux disparou TimeoutError em {dt_to:.2f}s")

            # 5. Polars, NumPy, Parquet, retenção 24h e quarentena no Linux
            agora_sp = datetime.now(FUSO_SP_HOST).replace(tzinfo=None, microsecond=0)
            ts_valido = agora_sp.strftime("%Y-%m-%d %H:%M:%S")
            ts_antigo = (agora_sp - timedelta(hours=26)).strftime("%Y-%m-%d %H:%M:%S")
            script_txt = (
                "from pathlib import Path\n"
                "ent = Path('/var/dados_engenharia/entrada')\n"
                "ent.mkdir(parents=True, exist_ok=True)\n"
                f"(ent / '01_valido_e_antigo.txt').write_text("
                f"'DataHora;Equipamento;Sensor;Grandeza;Unidade;Valor\\n"
                f"{ts_antigo};Forno 01;Termopar Superior (TT-01);Temperatura;°C;1400.00\\n"
                f"{ts_valido};Forno 01;Termopar Superior (TT-01);Temperatura;°C;1467.50\\n', encoding='utf-8')\n"
                "(ent / '02_corrompido.txt').write_text("
                "'DataHora;Equipamento;Sensor;Grandeza;Unidade;Valor\\nDATA_RUIM;Forno 01;TT-01;Temperatura;°C;100\\n', encoding='utf-8')\n"
                "(ent / '03_vazio.txt').write_text('', encoding='utf-8')\n"
            )
            compose(["exec", "-T", "etl", "python", "-c", script_txt], env=env)

            def painel_com_registro():
                st, _, raw = op.request("GET", "/api/registrosparquet/painel")
                if st == 200:
                    d = json.loads(raw)
                    if d["totalRegistros"] == 1:
                        return d
                return None

            painel_q = aguardar_condicao(painel_com_registro, "ETL processar TXT válido, filtrar >24h e quarentenar inválidos", prazo_s=15)
            reg0 = painel_q["ultimosRegistros"][0]
            assert_medicao_proxima(reg0["valor"], 1467.5, "valor Linux")
            assert_medicao_proxima(reg0["valorReferencia"], 1465.0, "valorReferencia Linux")
            assert_medicao_proxima(reg0["desvioReferencia"], 2.5, "desvioReferencia Linux")
            quarentena = sorted(compose(["exec", "-T", "etl", "ls", "/var/dados_engenharia/quarentena"], env=env).stdout.split())
            assert quarentena == ["02_corrompido.txt", "03_vazio.txt"], quarentena
            # Limpa quarentena de teste e base antes dos testes de simulação
            compose(["exec", "-T", "etl", "sh", "-c", "rm -rf /var/dados_engenharia/quarentena/*"], env=env)
            assert op.request("POST", "/api/simulacao/limpar")[0] == 200
            print("OK Polars/NumPy/Parquet, retenção 24h (>26h filtrado) e quarentena validados no Linux")

            # 6. Heartbeats independentes, falhas (coletor, ETL, dupla), preservação de tempo e retomada automática
            st_ini, _, raw_ini = op.request("POST", "/api/simulacao/iniciar")
            assert st_ini == 200 and json.loads(raw_ini)["estado"] == "emExecucao"
            aguardar_condicao(lambda: op.request("GET", "/api/registrosparquet/painel")[0] == 200, "primeiro Parquet gerado", prazo_s=15)

            # 6a. Interrupção e recuperação do coletor (SIGTERM)
            t_stop = time.monotonic()
            compose(["stop", "coletor"], env=env)
            dt_stop_col = time.monotonic() - t_stop
            s_p1 = aguardar_status(
                op,
                lambda d: not d["coletorOnline"] and d["processadorOnline"] and d["estado"] == "pausadaPorFalha",
                "pausa por falha do coletor",
            )
            seg_p1 = s_p1["segundosRestantes"]
            time.sleep(2.5)
            s_p1_chk = json.loads(op.request("GET", "/api/simulacao/status")[2])
            assert s_p1_chk["segundosRestantes"] == seg_p1, (seg_p1, s_p1_chk)
            compose(["start", "coletor"], env=env)
            s_r1 = aguardar_status(
                op,
                lambda d: d["coletorOnline"] and d["processadorOnline"] and d["estado"] == "emExecucao",
                "retomada automática após coletor voltar",
            )
            assert s_r1["segundosRestantes"] <= seg_p1 and s_r1["segundosRestantes"] >= seg_p1 - 5
            print(f"OK coletor stop ({dt_stop_col:.2f}s SIGTERM) -> pausadaPorFalha ({seg_p1}s fixo) -> retomada automática")

            # 6b. Interrupção e recuperação do ETL (SIGTERM)
            t_stop_e = time.monotonic()
            compose(["stop", "etl"], env=env)
            dt_stop_etl = time.monotonic() - t_stop_e
            s_p2 = aguardar_status(
                op,
                lambda d: d["coletorOnline"] and not d["processadorOnline"] and d["estado"] == "pausadaPorFalha",
                "pausa por falha do ETL",
            )
            seg_p2 = s_p2["segundosRestantes"]
            compose(["start", "etl"], env=env)
            s_r2 = aguardar_status(
                op,
                lambda d: d["coletorOnline"] and d["processadorOnline"] and d["estado"] == "emExecucao",
                "retomada automática após ETL voltar",
            )
            assert s_r2["segundosRestantes"] <= seg_p2 and s_r2["segundosRestantes"] >= seg_p2 - 5
            print(f"OK ETL stop ({dt_stop_etl:.2f}s SIGTERM) -> pausadaPorFalha ({seg_p2}s) -> retomada automática")

            # 6c. Falha simultânea dos dois serviços + retorno parcial mantém pausa + retorno total retoma
            compose(["stop", "coletor", "etl"], env=env)
            s_p3 = aguardar_status(
                op,
                lambda d: not d["coletorOnline"] and not d["processadorOnline"] and d["estado"] == "pausadaPorFalha",
                "falha simultânea coletor + ETL",
            )
            seg_p3 = s_p3["segundosRestantes"]
            compose(["start", "coletor"], env=env)
            aguardar_status(op, lambda d: d["coletorOnline"], "coletor voltar sozinho")
            time.sleep(2.0)
            s_parcial = json.loads(op.request("GET", "/api/simulacao/status")[2])
            assert s_parcial["estado"] == "pausadaPorFalha" and s_parcial["segundosRestantes"] == seg_p3, s_parcial
            compose(["start", "etl"], env=env)
            s_r3 = aguardar_status(op, lambda d: d["estado"] == "emExecucao", "retomada automática após retorno total")
            assert s_r3["segundosRestantes"] <= seg_p3 and s_r3["segundosRestantes"] >= seg_p3 - 5
            print(f"OK falha dupla ({seg_p3}s preservado), retorno parcial manteve pausa e retorno total retomou")

            # Parar manualmente e limpar base para iniciar sessão limpa de 300 segundos reais
            assert op.request("POST", "/api/simulacao/parar")[0] == 200
            aguardar_condicao(
                lambda: op.request("POST", "/api/simulacao/limpar")[0] == 200,
                "limpar base antes da sessão 300s", prazo_s=15,
            )
            aguardar_saudaveis(["web", "coletor", "etl", "caddy"], env=env, prazo_s=45)

            # 7. Sessão completa de 300 segundos reais + concorrência de leitura + métricas de carga
            if rodar_300s:
                print("7. Iniciando sessão completa de 300 segundos reais (com polling concorrente e coleta de métricas)...")
                t_ini_300 = time.monotonic()
                st_300, _, raw_300 = op.request("POST", "/api/simulacao/iniciar")
                assert st_300 == 200 and json.loads(raw_300)["estado"] == "emExecucao"

                etag = None
                leituras_200 = 0
                leituras_304 = 0
                erros_http = 0
                ultimo_total = 0
                stats_coletado = False
                amostras_restante = []

                while True:
                    decorrido = time.monotonic() - t_ini_300
                    st_s, _, raw_s = op.request("GET", "/api/simulacao/status")
                    assert st_s == 200, st_s
                    st_obj = json.loads(raw_s)

                    hdrs_req = {"Accept-Encoding": "gzip"}
                    if etag:
                        hdrs_req["If-None-Match"] = etag
                    st_p, hdr_p, raw_p = op.request("GET", "/api/registrosparquet/painel", headers=hdrs_req)
                    if st_p == 200:
                        leituras_200 += 1
                        etag = next((v for k, v in hdr_p.items() if k.lower() == "etag"), etag)
                        import gzip
                        enc = next((v for k, v in hdr_p.items() if k.lower() == "content-encoding"), "")
                        corpo = gzip.decompress(raw_p) if enc.lower() == "gzip" else raw_p
                        d_p = json.loads(corpo)
                        assert d_p["totalRegistros"] >= ultimo_total
                        ultimo_total = d_p["totalRegistros"]
                    elif st_p == 304:
                        leituras_304 += 1
                    elif st_p != 404:
                        erros_http += 1

                    # Coleta stats sob carga perto da metade da sessão (~120s)
                    if not stats_coletado and decorrido >= 120:
                        relatorio["stats_carga"] = coletar_stats(["web", "coletor", "etl", "caddy"], env=env)
                        stats_coletado = True
                        print(f"   [{decorrido:.0f}s] registros={ultimo_total}, 200={leituras_200}, 304={leituras_304}, restante={st_obj['segundosRestantes']}s")

                    if len(amostras_restante) == 0 or decorrido - amostras_restante[-1][0] >= 60:
                        amostras_restante.append((round(decorrido, 1), st_obj["segundosRestantes"], ultimo_total, st_obj["estado"]))
                        print(f"   [{decorrido:.1f}s] estado={st_obj['estado']} restante={st_obj['segundosRestantes']}s total={ultimo_total}")

                    if st_obj["estado"] == "concluida":
                        duracao_real = round(decorrido, 1)
                        assert 295 <= duracao_real <= 315, f"Duração fora da faixa esperada: {duracao_real}s"
                        assert st_obj["ativa"] is False and st_obj["segundosRestantes"] == 0
                        break
                    if decorrido > 330:
                        raise TimeoutError(f"Sessão de 300s não concluiu em 330s: {st_obj}")
                    time.sleep(2.0)

                # Aguarda 5s após conclusão para confirmar que NÃO reinicia automaticamente e o último TXT foi processado
                time.sleep(5.0)
                st_pos = json.loads(op.request("GET", "/api/simulacao/status")[2])
                assert st_pos["estado"] == "concluida" and st_pos["ativa"] is False
                st_pf, hdr_pf, raw_pf = op.request("GET", "/api/registrosparquet/painel")
                assert st_pf == 200
                total_final = json.loads(raw_pf)["totalRegistros"]
                assert total_final >= 350 and erros_http == 0, (total_final, erros_http)

                relatorio["sessao_300s"] = {
                    "duracao_real_s": duracao_real,
                    "total_registros": total_final,
                    "leituras_200": leituras_200,
                    "leituras_304": leituras_304,
                    "erros_http": erros_http,
                    "amostras": amostras_restante,
                }
                print("OK sessão completa de 300s reais concluída:", json.dumps(relatorio["sessao_300s"], ensure_ascii=False))
            else:
                relatorio["stats_carga"] = coletar_stats(["web", "coletor", "etl", "caddy"], env=env)
                total_final = 0

            # 8. Uso de disco nos volumes
            du_dados = compose(["exec", "-T", "web", "du", "-sh", "/var/dados_engenharia"], env=env).stdout.strip()
            du_chaves = compose(["exec", "-T", "web", "du", "-sh", "/var/dados_engenharia_chaves"], env=env).stdout.strip()
            n_proc = compose(["exec", "-T", "etl", "sh", "-c", "ls -1 /var/dados_engenharia/processados | wc -l"], env=env).stdout.strip()
            relatorio["disco"] = {
                "dados_telemetria": du_dados,
                "dados_chaves": du_chaves,
                "txt_processados": int(n_proc),
            }
            print("OK uso de disco:", relatorio["disco"])

            # 9. Persistência de dados E da sessão (chaves Data Protection) após reinicialização completa dos 4 containers
            compose(["restart", "web", "coletor", "etl", "caddy"], env=env, timeout=120)
            aguardar_saudaveis(["web", "coletor", "etl", "caddy"], env=env, prazo_s=90)
            # Mesmo cookie de sessão do Operador continua válido pós-restart (Data Protection persistida!)
            st_pos_r, _, raw_pos_r = op.request("GET", "/api/simulacao/status")
            assert st_pos_r == 200, f"Sessão não persistiu após restart de web (Data Protection?): {st_pos_r}"
            if rodar_300s:
                assert json.loads(raw_pos_r)["estado"] == "concluida"
                st_p_r, _, raw_p_r = op.request("GET", "/api/registrosparquet/painel")
                assert st_p_r == 200 and json.loads(raw_p_r)["totalRegistros"] == total_final
                n_proc_pos = int(compose(["exec", "-T", "etl", "sh", "-c", "ls -1 /var/dados_engenharia/processados | wc -l"], env=env).stdout.strip())
                assert n_proc_pos == relatorio["disco"]["txt_processados"]
            print("OK persistência de dados, Parquet, TXT e sessão/Data Protection após restart completo dos containers")

            relatorio["fim_sp"] = datetime.now(FUSO_SP_HOST).isoformat(timespec="seconds")
            print("\n=== RESUMO_DOCKER_LINUX_JSON ===")
            print(json.dumps(relatorio, indent=2, ensure_ascii=False))
        finally:
            print("Limpando apenas os recursos isolados do projeto de teste dadosengenharia_teste...")
            compose(["down", "-v"], env=env, check=False, timeout=120)
            limpar_redes_probe_orfas()


if __name__ == "__main__":
    pular = "--pular-300s" in sys.argv[1:]
    executar(rodar_300s=not pular)
