namespace DadosEngenharia.Server.Models;

public sealed record PainelTelemetria(
    int TotalRegistros,
    IReadOnlyList<RegistrosParquet> ResumoSensores,
    IReadOnlyList<RegistrosParquet> UltimosRegistros,
    string? EquipamentoSelecionado,
    string? SensorSelecionado,
    IReadOnlyList<RegistrosParquet> SerieGrafico);
