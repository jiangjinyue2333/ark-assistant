using System.Text.Json;
using ArkAssistant.Infrastructure;
using ArkAssistant.Integrations;

namespace ArkAssistant.Features;

internal sealed record ModelActivation(ContentRecord Model, AppSettings Settings, string Scope, string Description, SpeechActivation? Speech = null)
{
    public string[] Arguments(bool preview) => preview
        ? ["models", "activate", Model.Id, "--sub-services", "base", "--dry-run"]
        : ["models", "activate", Model.Id, "--sub-services", "base", "--yes"];

    public void VerifyPreview(JsonElement data) => ArkJson.VerifyPreview(data, "OpenModelChargeItem",
        JsonSerializer.Serialize(new { FoundationModelName = Model.Id, SubServices = new[] { "base" } }));
}
