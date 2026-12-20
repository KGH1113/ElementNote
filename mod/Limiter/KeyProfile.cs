using Newtonsoft.Json;

namespace ElementNoteMod.Limiter;

/// <summary>The part of the app's schema v2 that decides input. The app has
/// already removed ghosts. A separate ghost list can never veto a real key.</summary>
internal sealed class KeyProfile
{
  [JsonProperty("schemaVersion")] public int SchemaVersion { get; set; }
  [JsonProperty("source")] public string Source { get; set; }
  [JsonProperty("clientVersion")] public string ClientVersion { get; set; }
  [JsonProperty("sessionId")] public string SessionId { get; set; }
  [JsonProperty("revision")] public long Revision { get; set; }
  [JsonProperty("enabled", Required = Required.Always)] public bool Enabled { get; set; }
  [JsonProperty("profile")] public ProfileName Profile { get; set; }
  [JsonProperty("keys")] public string[] Keys { get; set; }

  internal sealed class ProfileName
  {
    [JsonProperty("id")] public string Id { get; set; }
  }

  internal bool Valid()
  {
    if (SchemaVersion != 2 || Source != "element-note" || Revision <= 0
      || string.IsNullOrWhiteSpace(SessionId) || SessionId.Length > 256
      || string.IsNullOrWhiteSpace(ClientVersion) || string.IsNullOrWhiteSpace(Profile?.Id)
      || Keys == null || Keys.Length > 512)
      return false;
    foreach (string key in Keys)
      if (key == null || key.Length > 128)
        return false;
    return true;
  }
}
