using System.Text.Json;
using ArkAssistant.Infrastructure;
using ArkAssistant.Integrations;

namespace ArkAssistant.Features;

internal sealed record EndpointDeployment(ContentRecord Model, AppSettings Settings, string Scope, string Name, string Project, string Description)
{
    public string Payload => JsonSerializer.Serialize(new
    {
        Name, ProjectName = Project,
        ModelReference = new { FoundationModel = new { Name = Model.Id, ModelVersion = Model.ModelVersion } }
    });

    public static void VerifyCapability(JsonElement data, ContentRecord model)
    {
        try
        {
            var reference = data.GetProperty("model_reference").GetProperty("FoundationModel");
            if (reference.Text("Name") != model.Id || reference.Text("ModelVersion") != model.ModelVersion ||
                !data.GetProperty("capabilities").GetProperty("share_service").GetBoolean() ||
                !data.GetProperty("supported_methods").EnumerateArray().Any(m => m.GetString() == "share_service") ||
                data.GetProperty("lifecycle_gate").GetProperty("blocked").GetBoolean())
                throw new UserFacingException("该精确模型版本尚未确认支持共享推理接入点，未准备创建请求。");
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException)
        { throw new UserFacingException("部署能力响应缺少必需字段，不能推断该版本可部署。"); }
    }

    public ContentRecord VerifyCreated(JsonElement endpoint, string id)
    {
        try
        {
            var model = endpoint.GetProperty("ModelReference").GetProperty("FoundationModel");
            if (endpoint.Text("Id") != id || endpoint.Text("Name") != Name || endpoint.Text("ProjectName") != Project ||
                model.Text("Name") != Model.Id || model.Text("ModelVersion") != Model.ModelVersion)
                throw new UserFacingException("接入点回读与确认的名称、项目或模型版本不一致。");
            return new(id, Name, endpoint.Text("Status"),
                $"接入点：{id}\r\n名称：{Name}\r\n项目：{Project}\r\n模型：{Model.Id}\r\n版本：{Model.ModelVersion}\r\n状态：{endpoint.Text("Status")}\r\n数据面调用：未验证。");
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException)
        { throw new UserFacingException("接入点回读缺少可核对的模型引用或身份字段。"); }
    }
}
