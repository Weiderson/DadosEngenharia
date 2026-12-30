[← Central de manuais](README.md) · [Guia 05 · Simulação](05-Simulacao-Sensores.md)

# DadosEngenharia — Planejamento da página Sobre (implementado)

> **Nota histórica:** esta especificação inicial de 18/12/2026 já foi implementada em `DadosEngenharia.client/src/app/sobre.html` (página pública acessível em `/#/sobre`).

## Da simulação à coleta industrial

Explicar ao visitante de onde vêm os dados que ele vê no painel. Hoje o arquivo `Scripts_ETL/sensores.json` guarda o cadastro e os parâmetros de cada sensor. O NumPy gera as medições simuladas com frequência, fase, amplitude e ruído próprios. O Chart.js exibe as últimas 30 leituras por equipamento e sensor.

Distinguir duas possibilidades futuras. Uma API ou banco de dados poderá fornecer o cadastro dos sensores. Outra fonte, como uma API industrial, um CLP ou um supervisório, poderá fornecer os valores e horários reais das medições, substituindo a geração pelo NumPy.

Usar o exemplo do TT-01 do Forno 01 para mostrar como uma resposta JSON se transforma no TXT de entrada. Explicar que manter o formato, as unidades, a identificação e a precisão temporal compatíveis permite reaproveitar o ETL, o Parquet, a API .NET e o painel Angular. Apresentar a integração de campo como evolução planejada.

Referência com exemplo e detalhes: [Do simulador à API de campo](05-Simulacao-Sensores.md).
