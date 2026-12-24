using DadosEngenharia.Server.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace DadosEngenharia.Server.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class RegistrosParquetController(RepositorioParquet repositorio) : ControllerBase
    {
        [HttpGet]
        public async Task<IActionResult> GetRegistros(CancellationToken ct)
        {
            try
            {
                var resposta = await repositorio.ObterTodosRegistrosAsync(ETagCorresponde, ct);
                AplicarCabecalhosCache(resposta.ETag);
                if (resposta.Registros is null)
                    return StatusCode(StatusCodes.Status304NotModified);

                return Ok(resposta.Registros);
            }
            catch (FileNotFoundException)
            {
                return NotFound("Arquivo Parquet não encontrado.");
            }
            catch (OperationCanceledException)
            {
                // Cliente fechou ou recarregou a página no meio da leitura
                return StatusCode(499);
            }
        }

        [HttpGet("painel")]
        public async Task<ActionResult<PainelTelemetria>> GetPainel(
            [FromQuery] string? equipamento,
            [FromQuery] string? sensor,
            CancellationToken ct)
        {
            try
            {
                var resposta = await repositorio.ObterPainelAsync(equipamento, sensor, ETagCorresponde, ct);
                AplicarCabecalhosCache(resposta.ETag);
                if (resposta.Painel is null)
                    return StatusCode(StatusCodes.Status304NotModified);

                return Ok(resposta.Painel);
            }
            catch (FileNotFoundException)
            {
                return NotFound("Arquivo Parquet não encontrado.");
            }
            catch (OperationCanceledException)
            {
                return StatusCode(499);
            }
        }

        private void AplicarCabecalhosCache(EntityTagHeaderValue tag)
        {
            Response.GetTypedHeaders().ETag = tag;
            Response.Headers.CacheControl = "private, no-cache, must-revalidate";
        }

        private bool ETagCorresponde(EntityTagHeaderValue tag) =>
            Request.GetTypedHeaders().IfNoneMatch?.Any(t =>
                t.Equals(EntityTagHeaderValue.Any) || t.Compare(tag, useStrongComparison: false)) == true;
    }
}
