using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using MillPulse.Core.Floor;
using MillPulse.Core.Simulation;

namespace MillPulse.Simulator;

/// <summary>Asks the API which machines exist, the way a plant gateway would be configured from the master data.</summary>
public sealed class MachineCatalogClient(HttpClient http)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public async Task<IReadOnlyList<SimulatedMachine>> GetMachinesAsync(CancellationToken cancellationToken)
    {
        var machines = await http.GetFromJsonAsync<List<CatalogMachine>>("/api/machines", Json, cancellationToken);
        return machines?.Select(m => new SimulatedMachine(m.Id, m.Code, m.SectionCode, m.Kind)).ToList() ?? [];
    }

    private sealed record CatalogMachine(int Id, string Code, string SectionCode, MachineKind Kind);
}
