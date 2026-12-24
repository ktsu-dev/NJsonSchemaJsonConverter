// Copyright (c) 2023-2026 ktsu-dev contributors

namespace ktsu.NJsonSchemaJsonConverter;

using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using NJsonSchema;
using NJsonSchema.Infrastructure;
using NJsonSchema.References;
using NJsonSchema.Visitors;

/// <summary>
/// A factory for creating JSON converters for NJsonSchema types.
/// </summary>
public class NJsonSchemaJsonConverterFactory : JsonConverterFactory
{
	/// <summary>
	/// Determines whether the specified type can be converted by this factory.
	/// </summary>
	/// <param name="typeToConvert">The type to check for conversion capability.</param>
	/// <returns>True if the type can be converted; otherwise, false.</returns>
	public override bool CanConvert(Type typeToConvert)
	{
		Ensure.NotNull(typeToConvert);
		return typeToConvert == typeof(JsonSchema) || typeToConvert.IsSubclassOf(typeof(JsonSchema));
	}

	/// <summary>
	/// Creates a JSON converter for the specified type.
	/// </summary>
	/// <param name="typeToConvert">The type to create a converter for.</param>
	/// <param name="options">Options to control the behavior during serialization and deserialization.</param>
	/// <returns>A JSON converter for the specified type.</returns>
	public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
	{
		Ensure.NotNull(typeToConvert);
		Type converterType = typeof(NJsonSchemaJsonConverter<>).MakeGenericType(typeToConvert);
		return (JsonConverter)Activator.CreateInstance(converterType, BindingFlags.Instance | BindingFlags.Public, binder: null, args: null, culture: null)!;
	}

	/// <summary>
	/// A JSON converter for NJsonSchema types.
	/// </summary>
	/// <typeparam name="T">The type of the object to convert.</typeparam>
	[SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes", Justification = "Instantiated via reflection in CreateConverter")]
	private sealed class NJsonSchemaJsonConverter<T> : JsonConverter<T>
		where T : JsonSchema
	{
		private static readonly PropertyRenameAndIgnoreSerializerContractResolver ContractResolver = JsonSchema.CreateJsonSerializerContractResolver(SchemaType.JsonSchema);

		/// <summary>
		/// Reads and converts the JSON to the specified type.
		/// </summary>
		/// <param name="reader">The reader to read the JSON from.</param>
		/// <param name="typeToConvert">The type to convert to.</param>
		/// <param name="options">Options to control the behavior during serialization and deserialization.</param>
		/// <returns>The converted value.</returns>
		public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
		{
			Ensure.NotNull(typeToConvert);

			// Boolean schemas are valid JSON Schema (draft 6+), but NJsonSchema only parses an object,
			// so they are built here: true accepts anything, false rejects everything.
			if (reader.TokenType is JsonTokenType.True or JsonTokenType.False)
			{
				T schema;
				try
				{
					schema = Activator.CreateInstance<T>();
				}
				catch (MissingMethodException ex)
				{
					// A subclass with no public parameterless constructor can't be built here. Report
					// it as a JsonException, as the object path does for the same type, so callers
					// that handle JsonException see it and System.Text.Json can add the path.
					throw new JsonException("Invalid JSON schema.", ex);
				}

				if (reader.TokenType is JsonTokenType.False)
				{
					schema.Not = new JsonSchema();
				}

				return schema;
			}

			// Write emits the schema as an inline object, so accept that. A string token holding
			// escaped schema text is still accepted, so data written in that form keeps loading.
			string json = reader.TokenType switch
			{
				JsonTokenType.StartObject => ReadRawValue(ref reader, options.MaxDepth),
				JsonTokenType.String => reader.GetString()!,
				_ => throw new JsonException(),
			};

			try
			{
				// Deserialize into T itself rather than JsonSchema, so a subclass such as
				// JsonSchemaProperty comes back as that type instead of failing the cast. This is what
				// JsonSchema.FromJsonAsync does, generalized over the target type.
				//
				// A $ref to a definition whose name holds a '/' only resolves with the '/' escaped as
				// "~1". Earlier versions of Write left it unescaped, so escape such pointers here,
				// letting the data they saved load again.
				T? schema = JsonSchemaSerialization.FromJsonAsync<T>(
					EscapeLocalReferences(NormalizeBooleanSubschemas(json, options.MaxDepth), options.MaxDepth),
					SchemaType.JsonSchema,
					documentPath: null,
					schema => new LocalOnlyJsonReferenceResolver(new JsonSchemaAppender(schema, new DefaultTypeNameGenerator())),
					ContractResolver,
					CancellationToken.None).GetAwaiter().GetResult();

				// Empty, whitespace-only or "null" text parses to no schema at all rather than
				// failing. A real JSON null never reaches Read, so this is malformed input; report it
				// here instead of leaving a null in a non-nullable property.
				//
				// NJsonSchema also doesn't check for reference cycles while parsing, so a $ref chain that
				// never reaches a real schema loads fine and then throws on the first Validate or
				// Write. Dereference every schema now, so the catch below reports it as malformed.
				new ReferenceCycleCheck().Visit(schema ?? throw new JsonException("Invalid JSON schema."));
				return schema;
			}
			catch (Exception ex) when (ex is not JsonException)
			{
				// Report a schema that fails to parse as a JsonException, like any other malformed
				// input, so callers that handle JsonException see it and System.Text.Json can add
				// the path and position.
				throw new JsonException("Invalid JSON schema.", ex);
			}
		}

		// NJsonSchema only accepts a boolean schema at the root. Draft 6+ allows a boolean
		// wherever a subschema can appear (properties, items, allOf, definitions, ...), so
		// rewrite those to the equivalent object form before NJsonSchema parses the schema:
		// true accepts anything ({}), false rejects everything ({"not":{}}).
		private static string NormalizeBooleanSubschemas(string json, int maxDepth)
		{
			if (!json.Contains("true", StringComparison.Ordinal) && !json.Contains("false", StringComparison.Ordinal))
			{
				return json;
			}

			JsonNode? root;
			try
			{
				root = JsonNode.Parse(json, nodeOptions: null, new JsonDocumentOptions { MaxDepth = maxDepth });
			}
			catch (JsonException)
			{
				return json;
			}

			if (root is null)
			{
				return json;
			}

			bool changed = false;
			root = NormalizeSchemaNode(root, ref changed);
			return changed ? root!.ToJsonString() : json;
		}

		private static readonly string[] SchemaMapKeywords =
		[
			"properties", "patternProperties", "definitions", "$defs", "dependentSchemas",
		];

		private static readonly string[] SingleSchemaKeywords =
		[
			"additionalProperties", "additionalItems", "contains", "propertyNames",
			"if", "then", "else", "not", "unevaluatedItems", "unevaluatedProperties", "contentSchema",
		];

		private static readonly string[] SchemaArrayKeywords =
		[
			"allOf", "anyOf", "oneOf", "prefixItems",
		];

		private static JsonNode? NormalizeSchemaNode(JsonNode? node, ref bool changed)
		{
			if (node is JsonValue value && value.TryGetValue(out bool accepts))
			{
				changed = true;
				return accepts
					? []
					: new JsonObject { ["not"] = new JsonObject() };
			}

			if (node is not JsonObject jsonObject)
			{
				return node;
			}

			foreach (string keyword in SchemaMapKeywords)
			{
				NormalizeSchemaMap(jsonObject, keyword, ref changed);
			}

			NormalizeDependencies(jsonObject, ref changed);

			foreach (string keyword in SingleSchemaKeywords)
			{
				NormalizeSchemaProperty(jsonObject, keyword, ref changed);
			}

			NormalizeItems(jsonObject, ref changed);

			foreach (string keyword in SchemaArrayKeywords)
			{
				NormalizeSchemaArrayProperty(jsonObject, keyword, ref changed);
			}

			return jsonObject;
		}

		private static void NormalizeSchemaMap(JsonObject jsonObject, string keyword, ref bool changed)
		{
			if (!jsonObject.TryGetPropertyValue(keyword, out JsonNode? mapNode) || mapNode is not JsonObject map)
			{
				return;
			}

			foreach (KeyValuePair<string, JsonNode?> property in map.ToList())
			{
				NormalizeMapEntry(map, property, ref changed);
			}
		}

		private static void NormalizeDependencies(JsonObject jsonObject, ref bool changed)
		{
			if (!jsonObject.TryGetPropertyValue("dependencies", out JsonNode? dependenciesNode) || dependenciesNode is not JsonObject dependencies)
			{
				return;
			}

			foreach (KeyValuePair<string, JsonNode?> property in dependencies.ToList())
			{
				if (property.Value is not JsonArray)
				{
					NormalizeMapEntry(dependencies, property, ref changed);
				}
			}
		}

		private static void NormalizeMapEntry(JsonObject map, KeyValuePair<string, JsonNode?> property, ref bool changed)
		{
			JsonNode? normalized = NormalizeSchemaNode(property.Value, ref changed);
			if (!ReferenceEquals(normalized, property.Value))
			{
				map[property.Key] = normalized;
			}
		}

		private static void NormalizeSchemaProperty(JsonObject jsonObject, string keyword, ref bool changed)
		{
			if (jsonObject.TryGetPropertyValue(keyword, out JsonNode? schemaNode))
			{
				JsonNode? normalized = NormalizeSchemaNode(schemaNode, ref changed);
				if (!ReferenceEquals(normalized, schemaNode))
				{
					jsonObject[keyword] = normalized;
				}
			}
		}

		private static void NormalizeItems(JsonObject jsonObject, ref bool changed)
		{
			if (!jsonObject.TryGetPropertyValue("items", out JsonNode? itemsNode))
			{
				return;
			}

			if (itemsNode is JsonArray items)
			{
				NormalizeSchemaArray(items, ref changed);
				return;
			}

			JsonNode? normalized = NormalizeSchemaNode(itemsNode, ref changed);
			if (!ReferenceEquals(normalized, itemsNode))
			{
				jsonObject["items"] = normalized;
			}
		}

		private static void NormalizeSchemaArrayProperty(JsonObject jsonObject, string keyword, ref bool changed)
		{
			if (jsonObject.TryGetPropertyValue(keyword, out JsonNode? arrayNode) && arrayNode is JsonArray array)
			{
				NormalizeSchemaArray(array, ref changed);
			}
		}

		private static void NormalizeSchemaArray(JsonArray array, ref bool changed)
		{
			for (int i = 0; i < array.Count; i++)
			{
				JsonNode? original = array[i];
				JsonNode? normalized = NormalizeSchemaNode(original, ref changed);
				if (!ReferenceEquals(normalized, original))
				{
					array[i] = normalized;
				}
			}
		}

		// NJsonSchema's default resolver fetches an http(s) $ref over the network, blocking the
		// deserializing thread and inlining whatever comes back. Deserializing must stay a local
		// operation on caller-supplied input, so URL references are refused; the catch in Read
		// reports that as a JsonException. File references need no override: Read passes no document
		// path, so NJsonSchema rejects them before it would load anything.
		private sealed class LocalOnlyJsonReferenceResolver(JsonSchemaAppender schemaAppender) : JsonReferenceResolver(schemaAppender)
		{
			public override Task<IJsonReference> ResolveUrlReferenceAsync(string url, CancellationToken cancellationToken = default) =>
				throw new NotSupportedException($"Resolving the external schema reference '{url}' is not supported.");
		}

		// Dereferences every schema in the graph. ActualSchema throws InvalidOperationException for
		// a reference cycle, and returns normally for valid recursion such as "$ref": "#".
		private sealed class ReferenceCycleCheck : JsonSchemaVisitorBase
		{
			protected override JsonSchema VisitSchema(JsonSchema schema, string path, string? typeNameHint)
			{
				_ = schema.ActualSchema;
				return schema;
			}
		}

		// GetRawText returns the value's original bytes, including any comments and trailing commas
		// the caller's options let the reader skip. The schema text is parsed again (to escape local
		// references and rewrite boolean subschemas) with default options, which reject both, so a
		// value read under such options is rewritten without them first (#132).
		private static string ReadRawValue(ref Utf8JsonReader reader, int maxDepth)
		{
			JsonReaderOptions readerOptions = reader.CurrentState.Options;
			using JsonDocument document = JsonDocument.ParseValue(ref reader);
			if (readerOptions.CommentHandling is JsonCommentHandling.Disallow && !readerOptions.AllowTrailingCommas)
			{
				return document.RootElement.GetRawText();
			}

			ArrayBufferWriter<byte> buffer = new();
			using (Utf8JsonWriter writer = new(buffer, new JsonWriterOptions
			{
				Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
				MaxDepth = maxDepth,
			}))
			{
				document.RootElement.WriteTo(writer);
			}

			return Encoding.UTF8.GetString(buffer.WrittenSpan);
		}

		/// <summary>
		/// Writes the specified value as JSON.
		/// </summary>
		/// <param name="writer">The writer to write the JSON to.</param>
		/// <param name="value">The value to write.</param>
		/// <param name="options">Options to control the behavior during serialization and deserialization.</param>
		public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
		{
#pragma warning disable KTSU0003
			ArgumentNullException.ThrowIfNull(value);
#pragma warning restore KTSU0003
			Ensure.NotNull(writer);

			// NJsonSchema's own ToJson always indents, so writing its text raw would split a compact
			// document (JSON Lines, log lines) across lines, and in an indented one would restart
			// the schema at column 0. Re-emit it through the writer so it follows the writer's
			// own formatting. Parse at the caller's MaxDepth (0 means the default of 64), capped at the
			// NJsonSchema reader's limit so we never write a schema it cannot read. The
			// default document limit would otherwise refuse a deep schema the caller allowed, and
			// the writer still enforces the caller's limit on the document as a whole.
			//
			// ToJson writes a $ref to a definition named "Foo/Bar" as "#/definitions/Foo/Bar", which
			// reads as a path through "Foo" to "Bar". Escape it as JSON Pointer requires, so the
			// schema can be read back.
			//
			// The schema is serialized without JsonSchema.ToJson, which sets SchemaVersion to draft-04 on
			// the caller's instance while it runs and puts the old value back afterwards. Two threads
			// writing one shared schema raced on that field, losing "$schema" from one output and leaving
			// the schema changed. ToJson's "$schema" is added here instead: draft-04 when the schema sets
			// none, written first as ToJson writes it.
			const int schemaReaderMaxDepth = 128;
			int maxDepth = Math.Min(options.MaxDepth, schemaReaderMaxDepth);
			JsonDocumentOptions documentOptions = new() { MaxDepth = maxDepth };
			using JsonDocument document = JsonDocument.Parse(EscapeLocalReferences(ToJson((JsonSchema)(object)value), maxDepth), documentOptions);
			JsonElement root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty(SchemaVersionProperty, out _))
			{
				root.WriteTo(writer);
				return;
			}

			writer.WriteStartObject();
			writer.WriteString(SchemaVersionProperty, DefaultSchemaVersion);
			foreach (JsonProperty property in root.EnumerateObject())
			{
				property.WriteTo(writer);
			}

			writer.WriteEndObject();
		}

		private const string SchemaVersionProperty = "$schema";

		// The "$schema" JsonSchema.ToJson writes for a schema whose SchemaVersion is null.
		private const string DefaultSchemaVersion = "http://json-schema.org/draft-04/schema#";

		// Rewrites each local "$ref" in a schema document that doesn't resolve as a JSON Pointer
		// (RFC 6901) but does once some of its '/' separators are read as part of a key, as they are
		// in "#/definitions/Foo/Bar" for a definition named "Foo/Bar". The rewritten pointer escapes
		// '%', '~' and '/' in each key ("#/definitions/Foo~1Bar"), which NJsonSchema decodes back to
		// the key after splitting the pointer. Pointers that already resolve, or that can't be
		// resolved either way, are left as they are, and the text is returned unchanged when no
		// pointer needed rewriting.
		private static string EscapeLocalReferences(string json, int maxDepth)
		{
			if (!json.Contains("\"$ref\"", StringComparison.Ordinal))
			{
				return json;
			}

			JsonDocumentOptions documentOptions = new() { MaxDepth = maxDepth };
			JsonNode? root = JsonNode.Parse(json, nodeOptions: null, documentOptions);
			if (root is null)
			{
				return json;
			}

			bool changed = false;
			EscapeLocalReferences(root, root, ref changed);
			return changed ? root.ToJsonString() : json;
		}

		private static void EscapeLocalReferences(JsonNode root, JsonNode? node, ref bool changed)
		{
			if (node is JsonObject jsonObject)
			{
				foreach (KeyValuePair<string, JsonNode?> property in jsonObject.ToList())
				{
					if (property.Key == "$ref"
						&& property.Value is JsonValue value
						&& value.TryGetValue(out string? pointer)
						&& EscapeLocalPointer(root, pointer) is string escaped)
					{
						jsonObject["$ref"] = escaped;
						changed = true;
					}
					else
					{
						EscapeLocalReferences(root, property.Value, ref changed);
					}
				}
			}
			else if (node is JsonArray jsonArray)
			{
				foreach (JsonNode? item in jsonArray)
				{
					EscapeLocalReferences(root, item, ref changed);
				}
			}
		}

		// Returns the escaped form of a local pointer that only resolves with some separators read as
		// part of a key, or null when it needs no rewriting or can't be resolved.
		private static string? EscapeLocalPointer(JsonNode root, string pointer)
		{
			if (!pointer.StartsWith("#/", StringComparison.Ordinal))
			{
				return null;
			}

			string[] segments = pointer[2..].Split('/');
			JsonNode? node = root;
			foreach (string segment in segments)
			{
				node = Child(node, UnescapeSegment(segment));
				if (node is null)
				{
					break;
				}
			}

			if (node is not null)
			{
				return null;
			}

			List<string> keys = [];
			return MatchKeys(root, segments, 0, keys, [])
				? "#/" + string.Join("/", keys.Select(EscapeSegment))
				: null;
		}

		// Finds keys that consume segments[start..] from node, each key one or more consecutive
		// segments joined by '/', trying the fewest segments per key first. failed remembers where
		// the rest of the pointer can't be matched, so the search stays polynomial; JsonNode keeps
		// reference equality, so each node is its own entry.
		private static bool MatchKeys(JsonNode node, string[] segments, int start, List<string> keys, HashSet<(JsonNode, int)> failed)
		{
			if (start == segments.Length)
			{
				return true;
			}

			if (failed.Contains((node, start)))
			{
				return false;
			}

			for (int end = start + 1; end <= segments.Length; end++)
			{
				string raw = string.Join("/", segments, start, end - start);
				string unescaped = UnescapeSegment(raw);
				string[] candidates = unescaped == raw ? [raw] : [raw, unescaped];
				foreach ((string key, JsonNode child) in candidates
					.Select(key => (key, child: Child(node, key)))
					.Where(match => match.child is not null)
					.Select(match => (match.key, match.child!)))
				{
					keys.Add(key);
					if (MatchKeys(child, segments, end, keys, failed))
					{
						return true;
					}

					keys.RemoveAt(keys.Count - 1);
				}
			}

			failed.Add((node, start));
			return false;
		}

		private static JsonNode? Child(JsonNode? node, string key) => node switch
		{
			JsonObject jsonObject => jsonObject.TryGetPropertyValue(key, out JsonNode? child) ? child : null,
			JsonArray jsonArray => int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out int index) && index < jsonArray.Count ? jsonArray[index] : null,
			_ => null,
		};

		// Decodes a pointer segment as NJsonSchema's resolver does.
		private static string UnescapeSegment(string segment) =>
			Uri.UnescapeDataString(segment).Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);

		private static string EscapeSegment(string key) =>
			key.Replace("%", "%25", StringComparison.Ordinal).Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);

		// NJsonSchema can only write a $ref as a path into the schema being written. A sub-schema
		// taken from a parent (JsonSchema.FromType<T>().Properties["X"]) can refer to the parent's
		// Definitions, and ToJson then throws InvalidOperationException. Report that as a
		// JsonException, like malformed input on the read side, so callers that handle JsonException
		// see it and System.Text.Json can add the path of the member being written.
		private static string ToJson(JsonSchema schema)
		{
			try
			{
				// formatting: default is Newtonsoft's Formatting.None; the writer applies its own formatting.
				return JsonSchemaSerialization.ToJson(schema, SchemaType.JsonSchema, ContractResolver, formatting: default);
			}
			catch (InvalidOperationException ex)
			{
				throw new JsonException(
					"The JSON schema could not be written. A schema that references definitions held by a parent schema must be written as part of that parent schema.",
					ex);
			}
		}
	}
}
