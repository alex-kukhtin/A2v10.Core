// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

using System;
using Newtonsoft.Json;

namespace A2v10.Metadata;

/* A field's type as the file writes it - a name, any case, as Newtonsoft reads an enum. A name that was a
 * type once and is not now is refused with the one that replaced it: a model writes from what it read
 * before, and 'cannot convert' sends it nowhere.
 */
public class ColumnTypeConverter : JsonConverter<ColumnType>
{
    private static readonly System.Collections.Generic.Dictionary<String, String> _retired = new(StringComparer.OrdinalIgnoreCase)
    {
        ["documentType"] = "a writer of a table of its own is keyed by a field of type 'moniker' (version >= 8678)"
    };

    public override Boolean CanWrite => false;

    public override void WriteJson(JsonWriter writer, ColumnType value, JsonSerializer serializer) =>
        throw new NotSupportedException();

    public override ColumnType ReadJson(JsonReader reader, Type objectType,
        ColumnType existingValue, Boolean hasExistingValue, JsonSerializer serializer)
    {
        var token = reader.Value?.ToString();
        if (token != null && _retired.TryGetValue(token, out var instead))
            throw new JsonSerializationException($"Field type '{token}' is retired: {instead}");
        if (token != null && Enum.TryParse<ColumnType>(token, ignoreCase: true, out var type))
            return type;
        throw new JsonSerializationException($"Unknown field type '{token}'");
    }
}

public class CommandBarItemConverter : JsonConverter<CommandBarItem>
{
    private const String SepToken = "$sep";

    public override void WriteJson(JsonWriter writer, CommandBarItem value, JsonSerializer serializer)
    {
        String token = value.Kind switch
        {
            CommandBarItemKind.Command => value.Command!.Value.ToString(),
            CommandBarItemKind.Separator => SepToken,
            _ => throw new JsonSerializationException($"Unknown CommandBarItemKind: {value.Kind}")
        };
        writer.WriteValue(token);
    }

    public override CommandBarItem ReadJson(JsonReader reader, Type objectType,
        CommandBarItem existingValue, Boolean hasExistingValue, JsonSerializer serializer)
    {
        if (reader.TokenType != JsonToken.String)
            throw new JsonSerializationException(
                $"A command bar item is a string - a command name or '{SepToken}' - got {reader.TokenType}");

        String token = (String)reader.Value!;

        return token switch
        {
            SepToken => CommandBarItem.Separator,
            _ => Enum.Parse<EntityCommandType>(token)
        };
    }
}