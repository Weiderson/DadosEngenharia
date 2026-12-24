namespace DadosEngenharia.Server;

// Centraliza a resolução da pasta de dados e os caminhos compartilhados com os scripts Python.
public sealed class ArmazenamentoDados(IWebHostEnvironment env, IConfiguration config)
{
    public string PastaBase { get; } = Path.GetFullPath(
        config["Dados:PastaBase"] ?? Path.Combine(env.ContentRootPath, "Dados"));

    public string PastaEntrada => Path.Combine(PastaBase, "entrada");
    public string PastaProcessados => Path.Combine(PastaBase, "processados");
    public string ArquivoParquet => Path.Combine(PastaBase, "dados_campo.parquet");
    public string FlagAtiva => Path.Combine(PastaBase, "simulacao.ativa");
    public string ArquivoRestante => Path.Combine(PastaBase, "simulacao.restante");

    public string Caminho(string nomeArquivo) => Path.Combine(PastaBase, nomeArquivo);

    public void GarantirPastaBase() => Directory.CreateDirectory(PastaBase);
}
