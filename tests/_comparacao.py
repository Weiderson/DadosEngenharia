"""Comparação controlada de valores decimais (Float64 / Parquet / JSON) nas suítes de teste.

Justificativa das tolerâncias:
- As medições dos sensores simulados são geradas com 2 casas decimais (precisão 0,01) e
  armazenadas em Float64 (IEEE-754, ~15–17 dígitos significativos) no Polars, NumPy e Parquet.
- `rel_tol=1e-9` e `abs_tol=1e-9` absorvem erros mínimos de representação binária (como
  subtração de decimais em ponto flutuante), mas continuam ~10.000× mais restritas que a
  resolução nominal dos sensores (0,01), impedindo mascarar divergências reais.
"""
import math

TOLERANCIA_RELATIVA = 1e-9
TOLERANCIA_ABSOLUTA = 1e-9


def medicao_proxima(
    obtido,
    esperado: float,
    *,
    rel_tol: float = TOLERANCIA_RELATIVA,
    abs_tol: float = TOLERANCIA_ABSOLUTA,
) -> bool:
    """Retorna True somente quando ambos os valores são numéricos finitos dentro da tolerância."""
    if isinstance(obtido, bool) or not isinstance(obtido, (int, float)):
        return False
    if isinstance(esperado, bool) or not isinstance(esperado, (int, float)):
        return False
    if not (math.isfinite(obtido) and math.isfinite(esperado)):
        return False
    return math.isclose(float(obtido), float(esperado), rel_tol=rel_tol, abs_tol=abs_tol)


def assert_medicao_proxima(
    obtido,
    esperado: float,
    contexto: str = "",
    *,
    rel_tol: float = TOLERANCIA_RELATIVA,
    abs_tol: float = TOLERANCIA_ABSOLUTA,
) -> None:
    """Falha com mensagem detalhada caso a medição decimal divirja além da tolerância."""
    if not medicao_proxima(obtido, esperado, rel_tol=rel_tol, abs_tol=abs_tol):
        detalhe = f" ({contexto})" if contexto else ""
        raise AssertionError(
            f"Valor decimal fora da tolerância{detalhe}: obtido={obtido!r}, "
            f"esperado={esperado!r}, rel_tol={rel_tol}, abs_tol={abs_tol}"
        )


def validar_limites_comparacao_float() -> None:
    """Valida limites da comparação decimal: pequenas derivações passam; erros relevantes e não finitos falham."""
    # Pequenas diferenças dentro da tolerância passam (inclusive perto de zero e negativos)
    assert medicao_proxima(1467.5 + 1e-11, 1467.5)
    assert medicao_proxima(1.32 - 1.45, -0.13)
    assert medicao_proxima(1e-12, 0.0)
    assert medicao_proxima(-1e-12, 0.0)
    assert medicao_proxima(-0.75 + 1e-11, -0.75)

    # Diferenças relevantes continuam sendo detectadas
    assert not medicao_proxima(1467.501, 1467.5)
    assert not medicao_proxima(1467.5 + 1e-5, 1467.5)
    assert not medicao_proxima(1e-6, 0.0)
    assert not medicao_proxima(-0.7501, -0.75)

    # Valores não finitos e tipos inválidos sempre falham
    assert not medicao_proxima(float("nan"), 0.0)
    assert not medicao_proxima(float("nan"), float("nan"))
    assert not medicao_proxima(float("inf"), float("inf"))
    assert not medicao_proxima(float("-inf"), -1.0)
    assert not medicao_proxima(None, 0.0)
    assert not medicao_proxima(True, 1.0)
    assert not medicao_proxima("1467.5", 1467.5)
