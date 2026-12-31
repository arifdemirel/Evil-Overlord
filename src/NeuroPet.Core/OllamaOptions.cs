namespace NeuroPet.Core;

// Legacy numeric ports remain local. A custom server only accepts text from the app.
public sealed record OllamaOptions(int Port = 0, bool TextGpu = false, int TextMinutes = 3,
    bool VisionGpu = true, int VisionMinutes = 1, string Address = "")
{
    public OllamaOptions Normalize() => this with
    {
        Address = ServiceAddress.Parse(Address, true) ?? "",
        Port = Port is > 0 and <= 65535 ? Port : 0,
        TextMinutes = Math.Clamp(TextMinutes, 0, 1440),
        VisionMinutes = Math.Clamp(VisionMinutes, 0, 1440)
    };

    public string Endpoint(string automatic) =>
        ServiceAddress.Parse(Address, true) ?? (Port is > 0 and <= 65535 ? $"http://127.0.0.1:{Port}" : automatic);

    public bool OnDevice() => new Uri(Endpoint("http://127.0.0.1:11434")).IsLoopback;

    public object ChatBody(string model, List<object> messages, bool vision)
    {
        var minutes = Math.Clamp(vision ? VisionMinutes : TextMinutes, 0, 1440);
        var options = new Dictionary<string, int>();
        if (!(vision ? VisionGpu : TextGpu)) options["num_gpu"] = 0;
        return new { model, messages, stream = false, keep_alive = minutes * 60, options };
    }
}
