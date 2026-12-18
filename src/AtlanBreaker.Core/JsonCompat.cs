using System;
using System.Collections.Generic;
using System.Text.Json;

// Replacement for System.Web.Script.Serialization.JavaScriptSerializer
// (removed from modern .NET). Only the shapes AtlanCore uses are
// supported: Dictionary<string,object> and List<Dictionary<string,object>>.
// Numbers materialize as long (integral) or double so existing
// Convert.ToInt32-based settings getters behave exactly as before.
namespace AtlanBreaker.Core
{
    static class JsonCompat
    {
        public static T Deserialize<T>(string json)
        {
            Type t = typeof(T);
            using (JsonDocument doc = JsonDocument.Parse(json))
            {
                object v = Convert(doc.RootElement);
                if (t == typeof(Dictionary<string, object>))
                {
                    Dictionary<string, object> d = v as Dictionary<string, object>;
                    if (d == null) throw new JsonException("Expected JSON object.");
                    return (T)(object)d;
                }
                if (t == typeof(List<Dictionary<string, object>>))
                {
                    List<Dictionary<string, object>> list = new List<Dictionary<string, object>>();
                    List<object> arr = v as List<object>;
                    if (arr == null) throw new JsonException("Expected JSON array.");
                    foreach (object item in arr)
                    {
                        Dictionary<string, object> d = item as Dictionary<string, object>;
                        if (d != null) list.Add(d);
                    }
                    return (T)(object)list;
                }
            }
            throw new NotSupportedException("JsonCompat only supports Dictionary<string,object> shapes.");
        }

        public static string Serialize(object value)
        {
            return JsonSerializer.Serialize(value);
        }

        static object Convert(JsonElement e)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Object:
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    foreach (JsonProperty p in e.EnumerateObject()) d[p.Name] = Convert(p.Value);
                    return d;
                case JsonValueKind.Array:
                    List<object> list = new List<object>();
                    foreach (JsonElement item in e.EnumerateArray()) list.Add(Convert(item));
                    return list;
                case JsonValueKind.String:
                    return e.GetString();
                case JsonValueKind.Number:
                    long l;
                    if (e.TryGetInt64(out l)) return l;
                    return e.GetDouble();
                case JsonValueKind.True:
                    return true;
                case JsonValueKind.False:
                    return false;
                default:
                    return null;
            }
        }
    }
}
