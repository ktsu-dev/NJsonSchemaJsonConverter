// Copyright (c) 2023-2026 ktsu-dev contributors

[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace ktsu.NJsonSchemaJsonConverter.Test;

using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NJsonSchema;

[TestClass]
public class NJsonSchemaJsonConverterFactoryTests
{
	private static readonly JsonSerializerOptions SerializerOptions = new()
	{
		Converters = { new NJsonSchemaJsonConverterFactory() },
	};

	private static readonly JsonSerializerOptions IndentedSerializerOptions = new(SerializerOptions)
	{
		WriteIndented = true,
	};

	private static readonly JsonSerializerOptions CommentSkippingSerializerOptions = new(SerializerOptions)
	{
		ReadCommentHandling = JsonCommentHandling.Skip,
	};

	private static readonly JsonSerializerOptions TrailingCommaSerializerOptions = new(SerializerOptions)
	{
		AllowTrailingCommas = true,
	};

	private static readonly JsonSerializerOptions LenientSerializerOptions = new(SerializerOptions)
	{
		ReadCommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true,
	};

	private readonly NJsonSchemaJsonConverterFactory factory = new();

	[TestMethod]
	public void CanConvertShouldReturnTrueForJsonSchemaType()
	{
		bool result = factory.CanConvert(typeof(JsonSchema));
		Assert.IsTrue(result);
	}

	[TestMethod]
	public void DeserializeShouldReturnJsonSchemaSubclass()
	{
		Assert.IsTrue(factory.CanConvert(typeof(JsonSchemaProperty)));
		string json = JsonSerializer.Serialize("""{"type":"string","minLength":2}""");

		JsonSchemaProperty? result = JsonSerializer.Deserialize<JsonSchemaProperty>(json, SerializerOptions);

		Assert.IsNotNull(result);
		Assert.AreEqual(JsonObjectType.String, result.Type);
		Assert.AreEqual(2, result.MinLength);
	}

	[TestMethod]
	public void DeserializeShouldReturnJsonSchemaSubclassInContainer()
	{
		string json = JsonSerializer.Serialize(new { Property = """{"type":"integer"}""" });

		PropertyContainer? result = JsonSerializer.Deserialize<PropertyContainer>(json, SerializerOptions);

		Assert.IsNotNull(result);
		Assert.IsNotNull(result.Property);
		Assert.AreEqual(JsonObjectType.Integer, result.Property.Type);
	}

	[TestMethod]
	public void DeserializeTrueShouldReturnSchemaThatAcceptsAnything()
	{
		JsonSchema? result = JsonSerializer.Deserialize<JsonSchema>("true", SerializerOptions);

		Assert.IsNotNull(result);
		Assert.IsEmpty(result.Validate("42"));
		Assert.IsEmpty(result.Validate("""{"a":[1,"b",null]}"""));
	}

	[TestMethod]
	public void DeserializeFalseShouldReturnSchemaThatRejectsEverything()
	{
		JsonSchema? result = JsonSerializer.Deserialize<JsonSchema>("false", SerializerOptions);

		Assert.IsNotNull(result);
		Assert.IsNotEmpty(result.Validate("42"));
		Assert.IsNotEmpty(result.Validate("{}"));
	}

	[TestMethod]
	[DataRow("true")]
	[DataRow("false")]
	[DataRow("{}")]
	public void DeserializeIntoSubclassWithoutParameterlessConstructorShouldThrowJsonException(string json)
	{
		JsonException ex = Assert.ThrowsExactly<JsonException>(() => JsonSerializer.Deserialize<SchemaWithoutParameterlessConstructor>(json, SerializerOptions));

		Assert.IsInstanceOfType<MissingMethodException>(ex.InnerException);
	}

	[TestMethod]
	public void DeserializeBooleanIntoSubclassWithoutParameterlessConstructorShouldReportPath()
	{
		JsonException ex = Assert.ThrowsExactly<JsonException>(() => JsonSerializer.Deserialize<NoCtorContainer>("""{"Schema":true}""", SerializerOptions));

		Assert.AreEqual("$.Schema", ex.Path);
	}

	[TestMethod]
	public void DeserializeBooleanSchemaPropertyInContainer()
	{
		SchemaContainer? accepting = JsonSerializer.Deserialize<SchemaContainer>("""{"Name":"a","Schema":true}""", SerializerOptions);
		SchemaContainer? rejecting = JsonSerializer.Deserialize<SchemaContainer>("""{"Name":"b","Schema":false}""", SerializerOptions);

		Assert.IsNotNull(accepting);
		Assert.IsNotNull(accepting.Schema);
		Assert.IsEmpty(accepting.Schema.Validate("\"x\""));
		Assert.IsNotNull(rejecting);
		Assert.IsNotNull(rejecting.Schema);
		Assert.IsNotEmpty(rejecting.Schema.Validate("\"x\""));
	}

	[TestMethod]
	public void DeserializeBooleanSchemaReturnsSubclass()
	{
		PropertyContainer? result = JsonSerializer.Deserialize<PropertyContainer>("""{"Property":false}""", SerializerOptions);

		Assert.IsNotNull(result);
		Assert.IsNotNull(result.Property);
		Assert.IsNotEmpty(result.Property.Validate("1"));
	}

	[TestMethod]
	public void DeserializeShouldLoadNestedBooleanSubschemasInProperties()
	{
		JsonSchema? result = JsonSerializer.Deserialize<JsonSchema>("""{"type":"object","properties":{"a":true,"b":false}}""", SerializerOptions);

		Assert.IsNotNull(result);
		Assert.IsNotNull(result.Properties["a"]);
		Assert.IsNotNull(result.Properties["b"]);
		Assert.IsEmpty(result.Properties["a"].Validate("42"));
		Assert.IsNotEmpty(result.Properties["b"].Validate("42"));
		Assert.IsEmpty(result.Validate("""{"a":"x"}"""));
		Assert.IsNotEmpty(result.Validate("""{"a":"x","b":1}"""));
	}

	[TestMethod]
	public void DeserializeShouldLoadBooleanItemsSchema()
	{
		JsonSchema? accepting = JsonSerializer.Deserialize<JsonSchema>("""{"type":"array","items":true}""", SerializerOptions);
		JsonSchema? rejecting = JsonSerializer.Deserialize<JsonSchema>("""{"type":"array","items":false}""", SerializerOptions);

		Assert.IsNotNull(accepting);
		Assert.IsNotNull(rejecting);
		Assert.IsEmpty(accepting.Validate("""[1,2]"""));
		Assert.IsNotEmpty(rejecting.Validate("""[1,2]"""));
	}

	[TestMethod]
	public void DeserializeShouldLoadNestedBooleanSubschemasInCombinatorsAndDefinitions()
	{
		string json = """{"allOf":[true,{"type":"string"}],"definitions":{"never":false},"$ref":"#/definitions/never"}""";
		JsonSchema? result = JsonSerializer.Deserialize<JsonSchema>(json, SerializerOptions);

		Assert.IsNotNull(result);
		Assert.IsNotEmpty(result.Validate("\"text\""));
	}

	[TestMethod]
	public void DeserializeShouldLoadNestedBooleanSubschemasFromStringToken()
	{
		string schemaJson = """{"type":"object","properties":{"a":true,"b":false}}""";
		string json = JsonSerializer.Serialize(schemaJson);
		JsonSchema? result = JsonSerializer.Deserialize<JsonSchema>(json, SerializerOptions);

		Assert.IsNotNull(result);
		Assert.IsNotNull(result.Properties["a"]);
		Assert.IsNotNull(result.Properties["b"]);
		Assert.IsEmpty(result.Properties["a"].Validate("42"));
		Assert.IsNotEmpty(result.Properties["b"].Validate("42"));
	}

	[TestMethod]
	public void CanConvertShouldReturnFalseForStringType()
	{
		bool result = factory.CanConvert(typeof(string));
		Assert.IsFalse(result);
	}

	[TestMethod]
	public void CanConvertShouldReturnFalseForIntType()
	{
		bool result = factory.CanConvert(typeof(int));
		Assert.IsFalse(result);
	}

	[TestMethod]
	public void CanConvertShouldReturnFalseForObjectType()
	{
		bool result = factory.CanConvert(typeof(object));
		Assert.IsFalse(result);
	}

	[TestMethod]
	public void SerializeShouldWriteValidJsonForSimpleSchema()
	{
		// Arrange
		JsonSchema schema = new()
		{
			Type = JsonObjectType.String,
		};

		// Act
		string json = JsonSerializer.Serialize(schema, SerializerOptions);

		// Assert - should be valid JSON containing the type
		Assert.IsNotNull(json);
		using JsonDocument doc = JsonDocument.Parse(json);
		Assert.AreEqual("string", doc.RootElement.GetProperty("type").GetString());
	}

	[TestMethod]
	public void SerializeShouldWriteValidJsonForSchemaWithProperties()
	{
		// Arrange
		JsonSchema schema = new()
		{
			Type = JsonObjectType.Object,
		};
		schema.Properties["name"] = new JsonSchemaProperty
		{
			Type = JsonObjectType.String,
		};
		schema.Properties["age"] = new JsonSchemaProperty
		{
			Type = JsonObjectType.Integer,
		};

		// Act
		string json = JsonSerializer.Serialize(schema, SerializerOptions);

		// Assert - should be valid JSON with properties
		Assert.IsNotNull(json);
		using JsonDocument doc = JsonDocument.Parse(json);
		Assert.IsTrue(doc.RootElement.GetProperty("properties").TryGetProperty("name", out _));
		Assert.IsTrue(doc.RootElement.GetProperty("properties").TryGetProperty("age", out _));
	}

	[TestMethod]
	public void DeserializeShouldParseSchemaFromStringToken()
	{
		// Arrange - the Read method expects a JSON string containing schema JSON
		string schemaJson = "{\"type\":\"string\"}";
		string json = JsonSerializer.Serialize(schemaJson);

		// Act
		JsonSchema? deserialized = JsonSerializer.Deserialize<JsonSchema>(json, SerializerOptions);

		// Assert
		Assert.IsNotNull(deserialized);
		Assert.AreEqual(JsonObjectType.String, deserialized.Type);
	}

	[TestMethod]
	public void DeserializeShouldParseSchemaWithPropertiesFromStringToken()
	{
		// Arrange
		string schemaJson = "{\"type\":\"object\",\"properties\":{\"name\":{\"type\":\"string\"},\"age\":{\"type\":\"integer\"}}}";
		string json = JsonSerializer.Serialize(schemaJson);

		// Act
		JsonSchema? deserialized = JsonSerializer.Deserialize<JsonSchema>(json, SerializerOptions);

		// Assert
		Assert.IsNotNull(deserialized);
		Assert.AreEqual(JsonObjectType.Object, deserialized.Type);
		Assert.AreEqual(2, deserialized.Properties.Count);
		Assert.IsTrue(deserialized.Properties.ContainsKey("name"));
		Assert.IsTrue(deserialized.Properties.ContainsKey("age"));
	}

	[TestMethod]
	public void DeserializeShouldThrowJsonExceptionForNonStringToken()
	{
		// Arrange - a JSON number, not a string
		string json = "42";

		// Act & Assert
		_ = Assert.ThrowsExactly<JsonException>(() =>
			JsonSerializer.Deserialize<JsonSchema>(json, SerializerOptions));
	}

	[TestMethod]
	public void SerializeShouldWriteSchemaInlineInsideContainer()
	{
		// Arrange
		JsonSchema schema = new()
		{
			Type = JsonObjectType.Object,
		};
		schema.Properties["id"] = new JsonSchemaProperty
		{
			Type = JsonObjectType.Integer,
		};

		SchemaContainer container = new()
		{
			Name = "TestSchema",
			Schema = schema,
		};

		// Act
		string json = JsonSerializer.Serialize(container, SerializerOptions);

		// Assert - the container JSON should have the schema written inline
		Assert.IsNotNull(json);
		using JsonDocument doc = JsonDocument.Parse(json);
		Assert.AreEqual("TestSchema", doc.RootElement.GetProperty("Name").GetString());
		Assert.AreEqual(JsonValueKind.Object, doc.RootElement.GetProperty("Schema").ValueKind);
	}

	[TestMethod]
	public void SerializeShouldHandleNullSchemaInContainer()
	{
		// Arrange
		SchemaContainer container = new()
		{
			Name = "NoSchema",
			Schema = null,
		};

		// Act
		string json = JsonSerializer.Serialize(container, SerializerOptions);

		// Assert
		Assert.IsNotNull(json);
		using JsonDocument doc = JsonDocument.Parse(json);
		Assert.AreEqual("NoSchema", doc.RootElement.GetProperty("Name").GetString());
		Assert.AreEqual(JsonValueKind.Null, doc.RootElement.GetProperty("Schema").ValueKind);
	}

	[TestMethod]
	public void SerializeShouldWriteCompactSchemaWhenNotIndented()
	{
		JsonSchema schema = new()
		{
			Type = JsonObjectType.Object,
		};
		schema.Properties["id"] = new JsonSchemaProperty
		{
			Type = JsonObjectType.Integer,
		};

		string json = JsonSerializer.Serialize(new SchemaContainer { Name = "Line", Schema = schema }, SerializerOptions);

		Assert.DoesNotContain("\n", json, "A compact document must stay on one line, as JSON Lines needs.");
		SchemaContainer? deserialized = JsonSerializer.Deserialize<SchemaContainer>(json, SerializerOptions);
		Assert.IsNotNull(deserialized);
		Assert.IsNotNull(deserialized.Schema);
		Assert.AreEqual(JsonObjectType.Integer, deserialized.Schema.Properties["id"].Type);
	}

	[TestMethod]
	public void SerializeShouldIndentSchemaWithEnclosingDocument()
	{
		JsonSchema schema = new()
		{
			Type = JsonObjectType.Object,
		};

		string json = JsonSerializer.Serialize(new SchemaContainer { Name = "Nested", Schema = schema }, IndentedSerializerOptions);

		// The schema's own members sit one level deeper than the container's "Schema" key.
		string typeLine = json.Split('\n').Single(line => line.Contains("\"type\"", StringComparison.Ordinal));
		Assert.StartsWith("    \"type\"", typeLine);
	}

	[TestMethod]
	public void DeserializeShouldParseSchemaFromStringInContainer()
	{
		// Arrange - container where Schema is a JSON string containing schema JSON
		string json = "{\"Name\":\"TestSchema\",\"Schema\":\"{\\\"type\\\":\\\"object\\\"}\"}";

		// Act
		SchemaContainer? deserialized = JsonSerializer.Deserialize<SchemaContainer>(json, SerializerOptions);

		// Assert
		Assert.IsNotNull(deserialized);
		Assert.AreEqual("TestSchema", deserialized.Name);
		Assert.IsNotNull(deserialized.Schema);
		Assert.AreEqual(JsonObjectType.Object, deserialized.Schema.Type);
	}

	[TestMethod]
	public void DeserializeShouldHandleNullSchemaInContainer()
	{
		// Arrange
		string json = "{\"Name\":\"NoSchema\",\"Schema\":null}";

		// Act
		SchemaContainer? deserialized = JsonSerializer.Deserialize<SchemaContainer>(json, SerializerOptions);

		// Assert
		Assert.IsNotNull(deserialized);
		Assert.AreEqual("NoSchema", deserialized.Name);
		Assert.IsNull(deserialized.Schema);
	}

	[TestMethod]
	[DataRow("\"not a schema\"")]
	[DataRow("\"{\\\"type\\\": \"")]
	public void DeserializeShouldThrowJsonExceptionForInvalidSchemaText(string json)
	{
		JsonException exception = Assert.ThrowsExactly<JsonException>(() =>
			JsonSerializer.Deserialize<JsonSchema>(json, SerializerOptions));

		Assert.IsNotNull(exception.InnerException, "The parser's own error should be kept as the inner exception.");
	}

	[TestMethod]
	[DataRow("\"\"")]
	[DataRow("\"   \"")]
	[DataRow("\"null\"")]
	public void DeserializeShouldThrowJsonExceptionForSchemaTextThatParsesToNothing(string json)
	{
		_ = Assert.ThrowsExactly<JsonException>(() =>
			JsonSerializer.Deserialize<JsonSchema>(json, SerializerOptions));

		JsonException exception = Assert.ThrowsExactly<JsonException>(() =>
			JsonSerializer.Deserialize<SchemaContainer>($$"""{"Name":"Empty","Schema":{{json}}}""", SerializerOptions));

		Assert.AreEqual("$.Schema", exception.Path);
	}

	[TestMethod]
	public void DeserializeShouldThrowJsonExceptionForInvalidSchemaTextInContainer()
	{
		string json = """{"Name":"Bad","Schema":"not a schema"}""";

		JsonException exception = Assert.ThrowsExactly<JsonException>(() =>
			JsonSerializer.Deserialize<SchemaContainer>(json, SerializerOptions));

		Assert.AreEqual("$.Schema", exception.Path);
	}

	[TestMethod]
	public void SerializeAndDeserializeShouldRoundTripSchema()
	{
		JsonSchema schema = new()
		{
			Type = JsonObjectType.Object,
		};
		schema.Properties["name"] = new JsonSchemaProperty
		{
			Type = JsonObjectType.String,
		};

		string json = JsonSerializer.Serialize(schema, SerializerOptions);
		JsonSchema? result = JsonSerializer.Deserialize<JsonSchema>(json, SerializerOptions);

		Assert.IsNotNull(result);
		Assert.AreEqual(JsonObjectType.Object, result.Type);
		Assert.IsTrue(result.Properties.ContainsKey("name"));
		Assert.AreEqual(JsonObjectType.String, result.Properties["name"].Type);
	}

	[TestMethod]
	public void SerializeAndDeserializeShouldRoundTripSchemaInContainer()
	{
		JsonSchema schema = new()
		{
			Type = JsonObjectType.Object,
		};
		schema.Properties["age"] = new JsonSchemaProperty
		{
			Type = JsonObjectType.Integer,
		};
		SchemaContainer container = new()
		{
			Name = "Settings",
			Schema = schema,
		};

		string json = JsonSerializer.Serialize(container, SerializerOptions);
		SchemaContainer? result = JsonSerializer.Deserialize<SchemaContainer>(json, SerializerOptions);

		Assert.IsNotNull(result);
		Assert.AreEqual("Settings", result.Name);
		Assert.IsNotNull(result.Schema);
		Assert.AreEqual(JsonObjectType.Object, result.Schema.Type);
		Assert.AreEqual(JsonObjectType.Integer, result.Schema.Properties["age"].Type);
	}

	[TestMethod]
	public void CreateConverterShouldReturnConverterForJsonSchemaType()
	{
		// Act
		JsonConverter converter = factory.CreateConverter(typeof(JsonSchema), SerializerOptions);

		// Assert
		Assert.IsNotNull(converter);
	}

	[TestMethod]
	public void DeserializeShouldNotFetchRemoteReference()
	{
		int port = GetFreeTcpPort();
		string prefix = $"http://127.0.0.1:{port}/";
		using HttpListener listener = new();
		listener.Prefixes.Add(prefix);
		listener.Start();

		int hits = 0;
		_ = Task.Run(async () =>
		{
			while (listener.IsListening)
			{
				HttpListenerContext context;
				try
				{
					context = await listener.GetContextAsync().ConfigureAwait(false);
				}
				catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
				{
					return;
				}

				Interlocked.Increment(ref hits);
				byte[] body = Encoding.UTF8.GetBytes("""{"type":"integer"}""");
				context.Response.ContentType = "application/json";
				await context.Response.OutputStream.WriteAsync(body).ConfigureAwait(false);
				context.Response.Close();
			}
		});

		string json = $$"""{"$ref":"{{prefix}}remote.json"}""";

		Assert.ThrowsExactly<JsonException>(() => JsonSerializer.Deserialize<JsonSchema>(json, SerializerOptions));
		Assert.AreEqual(0, Volatile.Read(ref hits));
	}

	[TestMethod]
	public void DeserializeShouldNotReadFileReference()
	{
		string path = Path.GetTempFileName();
		try
		{
			File.WriteAllText(path, """{"type":"integer"}""");
			string json = JsonSerializer.Serialize(new Dictionary<string, string> { ["$ref"] = path });

			Assert.ThrowsExactly<JsonException>(() => JsonSerializer.Deserialize<JsonSchema>(json, SerializerOptions));
		}
		finally
		{
			File.Delete(path);
		}
	}

	[TestMethod]
	public void DeserializeShouldStillResolveLocalReference()
	{
		const string json = """{"definitions":{"Item":{"type":"integer"}},"properties":{"item":{"$ref":"#/definitions/Item"}}}""";

		JsonSchema? result = JsonSerializer.Deserialize<JsonSchema>(json, SerializerOptions);

		Assert.IsNotNull(result);
		Assert.AreEqual(JsonObjectType.Integer, result.Properties["item"].ActualSchema.Type);
	}

	[TestMethod]
	[DataRow("""{"Schema": {"type":"object", /* c */ "definitions":{"A":{"type":"string"}}, "properties":{"a":{"$ref":"#/definitions/A"}}}}""", true, false)]
	[DataRow("{\"Schema\": {\"type\":\"object\", // c\n\"definitions\":{\"A\":{\"type\":\"string\"}}, \"properties\":{\"a\":{\"$ref\":\"#/definitions/A\"}}}}", true, false)]
	[DataRow("""{"Schema": {"definitions":{"A":{"type":"string"},},"properties":{"a":{"$ref":"#/definitions/A"}}}}""", false, true)]
	[DataRow("""{"Schema": {/* c */ "definitions":{"A":{"type":"string"},},"properties":{"a":{"$ref":"#/definitions/A"},},},}""", true, true)]
	public void DeserializeShouldResolveReferenceInSchemaWithCommentsOrTrailingCommas(string json, bool skipComments, bool allowTrailingCommas)
	{
		// The inline schema's raw text kept the comments and trailing commas the serializer's reader
		// skipped, so re-parsing it to escape local references threw (#132).
		JsonSerializerOptions options = (skipComments, allowTrailingCommas) switch
		{
			(true, false) => CommentSkippingSerializerOptions,
			(false, true) => TrailingCommaSerializerOptions,
			_ => LenientSerializerOptions,
		};

		SchemaContainer? result = JsonSerializer.Deserialize<SchemaContainer>(json, options);

		Assert.IsNotNull(result);
		Assert.IsNotNull(result.Schema);
		Assert.AreEqual(JsonObjectType.String, result.Schema.Properties["a"].ActualSchema.Type);
	}

	[TestMethod]
	public void DeserializeShouldNormalizeBooleanSubschemaInSchemaWithComments()
	{
		// The boolean-subschema rewrite parses the text too, and gave up silently on a comment.
		JsonSerializerOptions options = CommentSkippingSerializerOptions;
		const string json = """{"Schema": {/* c */ "properties":{"never":false}}}""";

		SchemaContainer? result = JsonSerializer.Deserialize<SchemaContainer>(json, options);

		Assert.IsNotNull(result);
		Assert.IsNotNull(result.Schema);
		Assert.IsNotNull(result.Schema.Properties["never"].Not, "false should load as {\"not\":{}}.");
	}

	[TestMethod]
	public void SerializeShouldThrowJsonExceptionForSubSchemaReferencingParentDefinitions()
	{
		JsonSchema generated = JsonSchema.FromType<ReferencingPerson>();
		PropertyContainer container = new() { Property = generated.Properties[nameof(ReferencingPerson.Address)] };

		JsonException exception = Assert.ThrowsExactly<JsonException>(() =>
			JsonSerializer.Serialize(container, SerializerOptions));

		Assert.IsInstanceOfType<InvalidOperationException>(exception.InnerException, "NJsonSchema's own error should be kept as the inner exception.");
		Assert.AreEqual("$.Property", exception.Path);
	}

	[TestMethod]
	public void SerializeShouldThrowJsonExceptionForReferenceToAnotherSchemasDefinition()
	{
		JsonSchema owner = new();
		JsonSchema target = new() { Type = JsonObjectType.String };
		owner.Definitions["Target"] = target;
		JsonSchema referencing = new() { Reference = target };

		JsonException exception = Assert.ThrowsExactly<JsonException>(() =>
			JsonSerializer.Serialize(referencing, SerializerOptions));

		Assert.IsNotNull(exception.InnerException);
	}

	[TestMethod]
	public void SerializeShouldStillWriteGeneratedDefinitionItself()
	{
		JsonSchema generated = JsonSchema.FromType<ReferencingPerson>();

		string json = JsonSerializer.Serialize(generated.Definitions[nameof(ReferencingAddress)], SerializerOptions);

		Assert.Contains(nameof(ReferencingAddress.Street), json);
	}

	[TestMethod]
	public void SerializeShouldHonourRaisedMaxDepthForDeeplyNestedSchema()
	{
		JsonSerializerOptions deepOptions = new(SerializerOptions) { MaxDepth = 512 };
		JsonSchema schema = CreateNestedSchema(40);

		string json = JsonSerializer.Serialize(schema, deepOptions);
		JsonSchema? result = JsonSerializer.Deserialize<JsonSchema>(json, deepOptions);

		Assert.IsNotNull(result);
		JsonSchema current = result;
		for (int level = 0; level < 40; level++)
		{
			current = current.Properties["c"];
		}

		Assert.AreEqual(JsonObjectType.Object, current.Type);
	}

	[TestMethod]
	public void SerializeRejectsSchemasDeeperThanTheReaderCanLoad()
	{
		JsonSerializerOptions deepOptions = new(SerializerOptions) { MaxDepth = 512 };
		JsonSchema schema = CreateNestedSchema(70);

		_ = Assert.Throws<JsonException>(() => JsonSerializer.Serialize(schema, deepOptions));
	}

	[TestMethod]
	public void SerializeShouldStillThrowJsonExceptionForDeeplyNestedSchemaWithDefaultMaxDepth()
	{
		JsonSchema schema = CreateNestedSchema(40);

		_ = Assert.Throws<JsonException>(() => JsonSerializer.Serialize(schema, SerializerOptions));
	}

	// Each nested object property adds two JSON levels ("properties", then the property name).
	private static JsonSchema CreateNestedSchema(int levels)
	{
		JsonSchema root = new() { Type = JsonObjectType.Object };
		JsonSchema current = root;
		for (int level = 0; level < levels; level++)
		{
			JsonSchemaProperty child = new() { Type = JsonObjectType.Object };
			current.Properties["c"] = child;
			current = child;
		}

		return root;
	}

	[TestMethod]
	[DataRow("""{"properties":{"a":{"$ref":"#/properties/a"}}}""")]
	[DataRow("""{"definitions":{"A":{"$ref":"#/definitions/B"},"B":{"$ref":"#/definitions/A"}},"properties":{"x":{"$ref":"#/definitions/A"}}}""")]
	public void DeserializeShouldThrowJsonExceptionForCyclicReferences(string schemaJson)
	{
		JsonException exception = Assert.ThrowsExactly<JsonException>(() =>
			JsonSerializer.Deserialize<JsonSchema>(schemaJson, SerializerOptions));
		Assert.IsInstanceOfType<InvalidOperationException>(exception.InnerException);

		string containerJson = JsonSerializer.Serialize(new { Name = "Cyclic", Schema = schemaJson });
		JsonException containerException = Assert.ThrowsExactly<JsonException>(() =>
			JsonSerializer.Deserialize<SchemaContainer>(containerJson, SerializerOptions));
		Assert.AreEqual("$.Schema", containerException.Path);
	}

	[TestMethod]
	[DataRow("""{"properties":{"child":{"$ref":"#"}}}""")]
	[DataRow("""{"definitions":{"N":{"type":"object","properties":{"next":{"$ref":"#/definitions/N"}}}},"properties":{"head":{"$ref":"#/definitions/N"}}}""")]
	public void DeserializeShouldAcceptRecursiveReferences(string schemaJson)
	{
		JsonSchema? result = JsonSerializer.Deserialize<JsonSchema>(schemaJson, SerializerOptions);

		Assert.IsNotNull(result);
		Assert.IsEmpty(result.Validate("{}"));
		string written = JsonSerializer.Serialize(result, SerializerOptions);
		JsonSchema? reread = JsonSerializer.Deserialize<JsonSchema>(written, SerializerOptions);
		Assert.IsNotNull(reread);
		Assert.AreEqual(written, JsonSerializer.Serialize(reread, SerializerOptions));
	}

	[TestMethod]
	[DataRow("Foo/Bar")]
	[DataRow("a~b/c")]
	[DataRow("api/v1/User")]
	[DataRow("50%/off")]
	[DataRow("a%20b")]
	[DataRow("Name Space/Type")]
	public void SerializeShouldRoundTripDefinitionNamesContainingSlash(string name)
	{
		JsonSchema definition = new() { Type = JsonObjectType.String };
		JsonSchema root = new() { Type = JsonObjectType.Object };
		root.Definitions[name] = definition;
		root.Properties["p"] = new JsonSchemaProperty { Reference = definition };

		string json = JsonSerializer.Serialize(root, SerializerOptions);
		JsonSchema? result = JsonSerializer.Deserialize<JsonSchema>(json, SerializerOptions);

		Assert.IsNotNull(result);
		Assert.AreSame(result.Definitions[name], result.Properties["p"].ActualSchema);
		Assert.AreEqual(json, JsonSerializer.Serialize(result, SerializerOptions));
	}

	[TestMethod]
	[DataRow("#/definitions/a~1b", "a/b")]
	[DataRow("#/definitions/a~0~1b", "a~/b")]
	[DataRow("#/definitions/a~01b", "a~1b")]
	[DataRow("#/definitions/a/b", "a/b")]
	public void DeserializeShouldResolveReferencesToDefinitionNamesContainingSlash(string reference, string name)
	{
		string json = """{"definitions":{""" + JsonSerializer.Serialize(name) + """:{"type":"string"},"other":{"type":"integer"}},"properties":{"p":{"$ref":""" + JsonSerializer.Serialize(reference) + "}}}";

		JsonSchema? result = JsonSerializer.Deserialize<JsonSchema>(json, SerializerOptions);

		Assert.IsNotNull(result);
		Assert.AreSame(result.Definitions[name], result.Properties["p"].ActualSchema);
	}

	private static int GetFreeTcpPort()
	{
		using TcpListener probe = new(IPAddress.Loopback, 0);
		probe.Start();
		return ((IPEndPoint)probe.LocalEndpoint).Port;
	}
}

public class SchemaContainer
{
	public string Name { get; set; } = string.Empty;
	public JsonSchema? Schema { get; set; }
}

public class PropertyContainer
{
	public JsonSchemaProperty? Property { get; set; }
}

public class ReferencingPerson
{
	public string Name { get; set; } = string.Empty;
	public ReferencingAddress Address { get; set; } = new();
}

public class ReferencingAddress
{
	public string Street { get; set; } = string.Empty;
}

public class SchemaWithoutParameterlessConstructor(int marker) : JsonSchema
{
	public int Marker { get; } = marker;
}

public class NoCtorContainer
{
	public SchemaWithoutParameterlessConstructor? Schema { get; set; }
}
