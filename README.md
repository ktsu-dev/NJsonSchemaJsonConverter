# ktsu.NJsonSchemaJsonConverter

> A `JsonConverterFactory` for System.Text.Json that enables seamless serialization and deserialization of NJsonSchema `JsonSchema` objects.

[![License](https://img.shields.io/github/license/ktsu-dev/NJsonSchemaJsonConverter.svg?label=License&logo=nuget)](LICENSE.md)
[![NuGet Version](https://img.shields.io/nuget/v/ktsu.NJsonSchemaJsonConverter?label=Stable&logo=nuget)](https://nuget.org/packages/ktsu.NJsonSchemaJsonConverter)
[![NuGet Version](https://img.shields.io/nuget/vpre/ktsu.NJsonSchemaJsonConverter?label=Latest&logo=nuget)](https://nuget.org/packages/ktsu.NJsonSchemaJsonConverter)
[![NuGet Downloads](https://img.shields.io/nuget/dt/ktsu.NJsonSchemaJsonConverter?label=Downloads&logo=nuget)](https://nuget.org/packages/ktsu.NJsonSchemaJsonConverter)
[![GitHub commit activity](https://img.shields.io/github/commit-activity/m/ktsu-dev/NJsonSchemaJsonConverter?label=Commits&logo=github)](https://github.com/ktsu-dev/NJsonSchemaJsonConverter/commits/main)
[![GitHub contributors](https://img.shields.io/github/contributors/ktsu-dev/NJsonSchemaJsonConverter?label=Contributors&logo=github)](https://github.com/ktsu-dev/NJsonSchemaJsonConverter/graphs/contributors)
[![GitHub Actions Workflow Status](https://img.shields.io/github/actions/workflow/status/ktsu-dev/NJsonSchemaJsonConverter/dotnet.yml?branch=main&label=Build&logo=github)](https://github.com/ktsu-dev/NJsonSchemaJsonConverter/actions)

## Introduction

`ktsu.NJsonSchemaJsonConverter` bridges the gap between [NJsonSchema](https://github.com/RicoSuter/NJsonSchema) and System.Text.Json. NJsonSchema provides its own JSON parsing and generation methods, but doesn't integrate natively with `System.Text.Json.Serialization`. This library provides a `JsonConverterFactory` that allows `JsonSchema` objects (and subclasses) to be serialized and deserialized as part of larger object graphs using `System.Text.Json.JsonSerializer`.

## Features

- **Full JsonSchema round-tripping** - Serialize and deserialize `JsonSchema` objects to/from JSON
- **Subclass support** - Automatically handles any type derived from `JsonSchema`
- **Drop-in integration** - Register as a converter in `JsonSerializerOptions` and it just works
- **Lightweight** - Single source file, minimal dependencies

## Installation

### Package Manager Console

```powershell
Install-Package ktsu.NJsonSchemaJsonConverter
```

### .NET CLI

```bash
dotnet add package ktsu.NJsonSchemaJsonConverter
```

### Package Reference

```xml
<PackageReference Include="ktsu.NJsonSchemaJsonConverter" Version="x.y.z" />
```

## Usage Examples

### Basic Setup

Register the converter factory in your `JsonSerializerOptions`:

```csharp
using ktsu.NJsonSchemaJsonConverter;
using System.Text.Json;

var options = new JsonSerializerOptions
{
    Converters = { new NJsonSchemaJsonConverterFactory() }
};
```

### Serializing an Object Containing a JsonSchema

```csharp
using NJsonSchema;
using System.Text.Json;

public class SchemaContainer
{
    public string Name { get; set; } = string.Empty;
    public JsonSchema? Schema { get; set; }
}

// Create a schema
var schema = await JsonSchema.FromTypeAsync<MyModel>();

var container = new SchemaContainer
{
    Name = "MyModel Schema",
    Schema = schema
};

// Serialize - the schema is written as an inline JSON object
string json = JsonSerializer.Serialize(container, options);
```

### Deserializing an Object Containing a JsonSchema

```csharp
// Deserialize - the schema is parsed back into a JsonSchema object
var result = JsonSerializer.Deserialize<SchemaContainer>(json, options);

// result.Schema is a fully functional JsonSchema instance
Console.WriteLine(result?.Schema?.Properties.Count);
```

### Using with Dependency Injection

```csharp
services.AddSingleton(new JsonSerializerOptions
{
    Converters = { new NJsonSchemaJsonConverterFactory() }
});
```

## How It Works

The converter handles `JsonSchema` serialization in two directions:

- **Writing**: Serializes the schema with NJsonSchema's serializer and writes it inline through the `Utf8JsonWriter`, adding `"$schema": draft-04` when the schema sets none, as `JsonSchema.ToJson()` does. Writing never modifies the schema, so one schema can be written from several threads at once
- **Reading**: Reads the JSON token as a string and parses it using `JsonSchema.FromJsonAsync()` to reconstruct the schema object

The factory uses reflection to create type-specific generic converter instances, supporting `JsonSchema` and any subclass.

Deserializing never touches the network or the file system. A `$ref` that points into the same document (`#/definitions/...`) is resolved as usual. A `$ref` to an external document, such as `http://...`, `https://...` or a file path, is rejected with a `JsonException` and nothing is fetched, so a schema read from untrusted input cannot make the process issue requests.

A `$ref` chain that never reaches a real schema, such as `{"properties":{"a":{"$ref":"#/properties/a"}}}` or two definitions that only point at each other, is also rejected with a `JsonException` when it is read, rather than loading and then failing on its first `Validate` or write. Valid recursion, such as `"$ref": "#"` or a definition whose property refers back to it, still loads.

A definition name may contain `/`. Its `$ref` is written with the `/` escaped as JSON Pointer requires (`#/definitions/Foo~1Bar` for `Foo/Bar`), and either that form or the unescaped `#/definitions/Foo/Bar` that earlier versions wrote is read back as the same definition.

## API Reference

### `NJsonSchemaJsonConverterFactory`

A `JsonConverterFactory` that creates converters for `JsonSchema` and its subclasses.

| Method                                          | Description                                                        |
|-------------------------------------------------|--------------------------------------------------------------------|
| `CanConvert(Type)`                              | Returns `true` for `JsonSchema` and any type deriving from it      |
| `CreateConverter(Type, JsonSerializerOptions)`  | Creates a type-specific `JsonConverter<T>` instance via reflection |

## Contributing

Contributions are welcome! Here's how you can help:

1. Fork the repository
2. Create your feature branch (`git checkout -b feature/amazing-feature`)
3. Commit your changes (`git commit -m 'Add some amazing feature'`)
4. Push to the branch (`git push origin feature/amazing-feature`)
5. Open a Pull Request

Please make sure to update tests as appropriate.

## License

This project is licensed under the MIT License - see the [LICENSE.md](LICENSE.md) file for details.
