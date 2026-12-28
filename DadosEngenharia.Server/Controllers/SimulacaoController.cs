using DadosEngenharia.Server.Seguranca;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using static DadosEngenharia.Server.MonitorSimulacao;

namespace DadosEngenharia.Server.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class SimulacaoController(
    MonitorSimulacao monitor,
    ArmazenamentoDados armazenamento,
    RepositorioParquet repositorioParquet) : ControllerBase
{
    [HttpGet("status")]
    public StatusSimulacao ObterStatus() =>
        TravaDados.Executar(monitor.Pasta, _ => monitor.Atualizar());

    [HttpPost("iniciar")]
    [Authorize(Roles = PerfisAcesso.Operador)]
    [ValidarCsrf]
    public ActionResult<StatusSimulacao> Iniciar()
    {
        var status = TravaDados.Executar(monitor.Pasta, _ => monitor.Atualizar(iniciar: true));
        if (!status.ServicoOnline) return BadRequest(status);
        return status;
    }

    [HttpPost("parar")]
    [Authorize(Roles = PerfisAcesso.Operador)]
    [ValidarCsrf]
    public StatusSimulacao Parar() =>
        TravaDados.Executar(monitor.Pasta, _ =>
        {
            monitor.Parar();
            return monitor.Atualizar();
        });

    [HttpPost("limpar")]
    [Authorize(Roles = PerfisAcesso.Operador)]
    [ValidarCsrf]
    public IActionResult LimparDados() =>
        TravaDados.Executar<IActionResult>(monitor.Pasta, trava =>
        {
            if (monitor.Atualizar().Ativa)
            {
                return BadRequest(new { mensagem = "Pare a simulação antes de limpar os dados." });
            }

            using var processamento = trava.TentarBloquearProcessamento();
            if (processamento is null)
                return Conflict(new { mensagem = "ETL ocupado. Tente limpar novamente após o processamento." });

            monitor.Parar();
            System.IO.File.Delete(armazenamento.ArquivoParquet);
            repositorioParquet.InvalidarCache();

            foreach (var pasta in new[] { armazenamento.PastaEntrada, armazenamento.PastaProcessados })
            {
                if (!Directory.Exists(pasta)) continue;

                foreach (var arquivo in Directory.GetFiles(pasta, "*.txt"))
                {
                    System.IO.File.Delete(arquivo);
                }
            }

            return Ok(new { mensagem = "Base de dados e arquivos limpos com sucesso." });
        });
}
