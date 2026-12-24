// Copyright (c) 2023-2026 ktsu-dev contributors

namespace ktsu.NJsonSchemaJsonConverter.Test;

using System.Collections.Concurrent;
using System.Text.Json;
using NJsonSchema;

/// <summary>
/// Writing a schema must not change it, even for a moment, so one cached schema can be written from many
/// threads at once.
/// </summary>
/// <remarks>
/// <c>JsonSchema.ToJson()</c> sets <c>SchemaVersion</c> to draft-04 while it serializes and then puts the old
/// value back. Two threads writing the same schema raced on that field: one could serialize while the other had
/// put back <c>null</c>, losing <c>"$schema"</c>, and the schema could be left holding draft-04 (#116).
/// </remarks>
[TestClass]
public class ConcurrentWriteTests
{
	private const string Draft04 = "http://json-schema.org/draft-04/schema#";

	private const string SchemaWithReferences = """
		{
		  "type": "object",
		  "properties": {
		    "home": { "$ref": "#/definitions/Address" },
		    "work": { "$ref": "#/definitions/Address" },
		    "tags": { "type": "array", "items": { "$ref": "#/definitions/Tag" } }
		  },
		  "definitions": {
		    "Address": { "type": "object", "properties": { "street": { "type": "string" }, "next": { "$ref": "#/definitions/Address" } } },
		    "Tag": { "type": "string", "minLength": 1 }
		  }
		}
		""";

	private static readonly JsonSerializerOptions SerializerOptions = new()
	{
		Converters = { new NJsonSchemaJsonConverterFactory() },
	};

	[TestMethod]
	public async Task WriteNeverChangesTheSchemaVersionEvenWhileItRuns()
	{
		JsonSchema schema = await JsonSchema.FromJsonAsync(SchemaWithReferences).ConfigureAwait(false);
		Assert.IsNull(schema.SchemaVersion);

		using CancellationTokenSource done = new();
		ConcurrentBag<string> observed = [];
		Task watcher = Task.Run(() =>
		{
			while (!done.IsCancellationRequested)
			{
				if (schema.SchemaVersion is string version)
				{
					observed.Add(version);
				}
			}
		});

		for (int i = 0; i < 2000; i++)
		{
			_ = JsonSerializer.Serialize(schema, SerializerOptions);
		}

		await done.CancelAsync().ConfigureAwait(false);
		await watcher.ConfigureAwait(false);

		Assert.IsEmpty(observed, $"Write set SchemaVersion to '{observed.FirstOrDefault()}' while it ran.");
		Assert.IsNull(schema.SchemaVersion);
	}

	[TestMethod]
	public async Task WritingOneSchemaFromManyThreadsGivesTheSingleThreadedOutputEveryTime()
	{
		JsonSchema expectedSource = await JsonSchema.FromJsonAsync(SchemaWithReferences).ConfigureAwait(false);
		string expected = JsonSerializer.Serialize(expectedSource, SerializerOptions);

		JsonSchema shared = await JsonSchema.FromJsonAsync(SchemaWithReferences).ConfigureAwait(false);
		ConcurrentBag<string> mismatches = [];
		Parallel.For(0, 5000, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(4, Environment.ProcessorCount) }, _ =>
		{
			string json = JsonSerializer.Serialize(shared, SerializerOptions);
			if (json != expected)
			{
				mismatches.Add(json);
			}
		});

		Assert.IsEmpty(mismatches, $"{mismatches.Count} writes differed, e.g. {mismatches.FirstOrDefault()}");
		Assert.IsNull(shared.SchemaVersion, "Writing left the shared schema's SchemaVersion changed.");
	}

	[TestMethod]
	public async Task ASchemaWithNoSchemaVersionIsWrittenWithDraft04First()
	{
		JsonSchema schema = await JsonSchema.FromJsonAsync("""{"type":"string"}""").ConfigureAwait(false);

		string json = JsonSerializer.Serialize(schema, SerializerOptions);

		Assert.AreEqual($$"""{"$schema":"{{Draft04}}","type":"string"}""", json);
	}

	[TestMethod]
	public async Task ASchemaVersionThatIsSetIsWrittenOnceAsItIs()
	{
		const string draft07 = "http://json-schema.org/draft-07/schema#";
		JsonSchema schema = await JsonSchema.FromJsonAsync($$"""{"$schema":"{{draft07}}","type":"string"}""").ConfigureAwait(false);

		string json = JsonSerializer.Serialize(schema, SerializerOptions);

		Assert.AreEqual($$"""{"$schema":"{{draft07}}","type":"string"}""", json);
		Assert.AreEqual(draft07, schema.SchemaVersion);
	}
}
