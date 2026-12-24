namespace DadosEngenharia.Server.Models
{
    public class RegistrosParquet
    {
        public long? Id { get; set; }
        public DateTime? DataHora { get; set; }
        public string? Equipamento { get; set; } = string.Empty;
        public string? Sensor { get; set; } = string.Empty;    // Ex: "TT-01" ou "Sensor Câmara"
        public string? Grandeza { get; set; } = string.Empty;  // Ex: "Temperatura", "Pressão", "Vazão", "Potência"
        public string? Unidade { get; set; } = string.Empty;   // Ex: "°C", "bar", "m³/h", "kW"
        public double? Valor { get; set; }
        public double? ValorReferencia { get; set; }
        public double? DesvioReferencia { get; set; }
    }
}
