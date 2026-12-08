using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace GrifballWebApp.Server;

/// <summary>
/// The OpenAPI document's schema names (Program.cs, CustomSchemaIds), which become the generated client's type names:
/// a type's own name, with its namespace's last segment in front only when another of the app's types has the same name
/// (TeamPage's and Teams' PlayerDto), and a generic type's arguments after "Of" (PaginationResultOfUserMergeDto).
/// </summary>
public static class OpenApiSchemaIds
{
    private const string AppPrefix = "GrifballWebApp";

    private static readonly Lazy<HashSet<string>> AppAmbiguousNames = new(() => AmbiguousNames(AppAssemblies()));

    /// <summary>The schema name of <paramref name="type"/>, among the app's own types.</summary>
    public static string For(Type type) => For(type, AppAmbiguousNames.Value);

    /// <summary>The schema name of <paramref name="type"/>, qualified when its name is one of <paramref name="ambiguous"/>.</summary>
    public static string For(Type type, IReadOnlySet<string> ambiguous)
    {
        if (type.IsArray)
            return $"ArrayOf{For(type.GetElementType()!, ambiguous)}";

        var name = NameOf(type);
        if (ambiguous.Contains(name))
        {
            var ns = $"{type.Namespace}"; // none: a type outside any namespace keeps its name
            name = ns[(ns.LastIndexOf('.') + 1)..] + name;
        }

        return type.IsGenericType
            ? $"{name}Of{string.Join("And", type.GetGenericArguments().Select(a => For(a, ambiguous)))}"
            : name;
    }

    /// <summary>
    /// The names more than one of these assemblies' public types share: only a public type can be a schema, so an internal
    /// helper never renames a DTO. Two schemas whose names and namespaces' last segments both match are refused
    /// (<see cref="SchemaReferenceIds"/>), which the startup test (it fetches the document) fails on.
    /// </summary>
    public static HashSet<string> AmbiguousNames(IEnumerable<Assembly> assemblies)
        => assemblies.SelectMany(a => a.GetTypes())
            .Where(t => t.IsVisible && !t.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false))
            .GroupBy(NameOf)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>The server and every one of the app's assemblies it references, directly or not.</summary>
    public static List<Assembly> AppAssemblies()
    {
        var found = new Dictionary<string, Assembly>(StringComparer.Ordinal);
        var pending = new Stack<Assembly>([typeof(OpenApiSchemaIds).Assembly]);
        while (pending.TryPop(out var assembly))
        {
            if (!found.TryAdd(assembly.GetName().Name!, assembly))
                continue;
            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                if (reference.Name!.StartsWith(AppPrefix, StringComparison.Ordinal) && !found.ContainsKey(reference.Name))
                    pending.Push(Assembly.Load(reference));
            }
        }
        return [.. found.Values];
    }

    /// <summary>A type's name without its generic arity, its declaring types' names in front ("Outer" + "Inner").</summary>
    private static string NameOf(Type type)
    {
        var name = type.Name;
        var tick = name.IndexOf('`');
        if (tick >= 0)
            name = name[..tick];
        return type.IsNested ? NameOf(type.DeclaringType!) + name : name;
    }
}

/// <summary>
/// Which of a type's schemas are components, and their names (Program.cs, CreateSchemaReferenceId): the generator's own
/// choice of what to inline, <see cref="OpenApiSchemaIds"/>' names. The generator keeps the first schema of a name and
/// says nothing about a second type's, so a name two types would share is refused here.
/// </summary>
public sealed class SchemaReferenceIds
{
    private readonly ConcurrentDictionary<string, Type> _owners = new(StringComparer.Ordinal);

    public string? For(JsonTypeInfo type)
        => OpenApiOptions.CreateDefaultSchemaReferenceId(type) is null
            ? null
            : Claim(Nullable.GetUnderlyingType(type.Type) ?? type.Type);

    private string Claim(Type type)
    {
        var id = OpenApiSchemaIds.For(type);
        var owner = _owners.GetOrAdd(id, type);
        return owner == type ? id : throw new InvalidOperationException($"Two types would be the schema {id}: {owner} and {type}");
    }
}

/// <summary>The generator's own marks on a schema it has not yet turned into a component (no public names for them).</summary>
internal static class GeneratorMetadata
{
    public const string SchemaId = "x-schema-id";
    public const string NullableProperty = "x-is-nullable-property";
    public const string RefDescription = "x-ref-description";
}

/// <summary>
/// Works around dotnet/aspnetcore#69864 (open): the generator throws InvalidCastException, and serves no document at all,
/// for a nullable enum parameter with a default (GET /gamertag-claims' status). Describing it as the enum itself, to the
/// API explorer only, lets the generator write the default; binding is untouched.
/// </summary>
public sealed class NullableEnumDefaultsProvider : IApiDescriptionProvider
{
    /// <summary>After MVC's own provider, which makes the descriptions.</summary>
    public int Order => 0;

    public void OnProvidersExecuting(ApiDescriptionProviderContext context)
    {
        foreach (var parameter in context.Results.SelectMany(r => r.ParameterDescriptions))
        {
            if (parameter.ParameterDescriptor is ControllerParameterDescriptor { ParameterInfo.HasDefaultValue: true }
                && parameter.Type is { } type && Nullable.GetUnderlyingType(type) is { IsEnum: true } underlying)
                parameter.Type = underlying;
        }
    }

    public void OnProvidersExecuted(ApiDescriptionProviderContext context)
    {
        // Nothing to do once every provider has run
    }
}

/// <summary>
/// Marks every property of an object schema required (Program.cs): the API writes each property, null or not
/// (<see cref="ApiJson"/> ignores none), so the generated client's types need no optional properties. Nullability still
/// comes from the types. A property left out when null (<c>[JsonIgnore(Condition = WhenWritingNull)]</c>) or default
/// stays optional. Properties are named as the generator's serializer contract names them.
/// </summary>
public sealed class EveryPropertyRequiredFilter : IOpenApiSchemaTransformer
{
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        if (schema.Properties is not { Count: > 0 } properties)
            return Task.CompletedTask;

        var sometimesLeftOut = context.JsonTypeInfo.Properties
            .Where(p => p.AttributeProvider?.GetCustomAttributes(typeof(JsonIgnoreAttribute), true)
                .OfType<JsonIgnoreAttribute>().Any(a => a.Condition != JsonIgnoreCondition.Never) == true)
            .Select(p => p.Name)
            .ToHashSet(StringComparer.Ordinal);

        schema.Required = new SortedSet<string>(properties.Keys.Where(k => !sometimesLeftOut.Contains(k)), StringComparer.Ordinal);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Types every enum (Program.cs): the generator lists a string enum's names without a "type". An enum the API sends as
/// its number is an integer enum: it says so with a <c>[JsonConverter(typeof(JsonNumberEnumConverter&lt;T&gt;))]</c> of its
/// own (brackets-model's Status, ViewerData.cs); that one doesn't change what is written (the global converter outranks a
/// type's), so each property of it carries the same converter, which does (OpenApiSchemasTests holds them to it).
/// </summary>
public sealed class NumberEnumSchemaFilter : IOpenApiSchemaTransformer
{
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        var type = Nullable.GetUnderlyingType(context.JsonTypeInfo.Type) ?? context.JsonTypeInfo.Type;
        if (!type.IsEnum)
            return Task.CompletedTask;

        if (SentAsNumber(type))
        {
            schema.Type = JsonSchemaType.Integer;
            schema.Format = "int32";
            schema.Enum = [.. Enum.GetValues(type).Cast<object>().Select(v => (JsonNode)JsonValue.Create(Convert.ToInt32(v, CultureInfo.InvariantCulture)))];
        }
        else if (schema.Enum is { Count: > 0 } names)
        {
            // A nullable property's list can end in null; the component is every property's, so null stays out of it
            schema.Enum = [.. names.Where(v => v is not null && !v.IsJsonNullSentinel() && v.GetValueKind() != JsonValueKind.Null)];
            schema.Type = JsonSchemaType.String;
        }
        return Task.CompletedTask;
    }

    /// <summary>An enum that says it is sent as its number: a JsonNumberEnumConverter of its own.</summary>
    public static bool SentAsNumber(Type type)
        => type.IsEnum && IsNumberEnumConverter(type.GetCustomAttribute<JsonConverterAttribute>()?.ConverterType);

    /// <summary>A <c>JsonNumberEnumConverter&lt;T&gt;</c>.</summary>
    public static bool IsNumberEnumConverter(Type? converter)
        => converter is { IsGenericType: true } && converter.GetGenericTypeDefinition() == typeof(JsonNumberEnumConverter<>);
}

/// <summary>
/// A file is a binary string, written where it is used (Program.cs), which the client makes a Blob. The generator would
/// describe <c>FileResult</c> (what several actions declare) as an object of its properties, and make a component of
/// IFormFile, FileContentResult and FileStreamResult.
/// </summary>
public sealed class BinaryFileSchemaFilter : IOpenApiSchemaTransformer
{
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        var type = context.JsonTypeInfo.Type;
        if (type != typeof(IFormFile) && !typeof(FileResult).IsAssignableFrom(type))
            return Task.CompletedTask;

        schema.Type = JsonSchemaType.String;
        schema.Format = "binary";
        schema.Properties = null;
        schema.Required = null;
        schema.Metadata?.Remove(GeneratorMetadata.SchemaId);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Describes requests and responses as application/json only, where it is one of their media types (Program.cs). ASP.NET
/// also accepts text/json and application/*+json and offers text/plain and text/json, which the client never uses; one
/// media type gives the generated client one method per operation. A form upload, problem details and text alone stay.
/// </summary>
public sealed class JsonOnlyOperationFilter : IOpenApiOperationTransformer
{
    private const string Json = "application/json";

    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        KeepJsonOnly(operation.RequestBody?.Content);
        foreach (var response in operation.Responses?.Values.AsEnumerable() ?? [])
            KeepJsonOnly(response.Content);
        return Task.CompletedTask;
    }

    private static void KeepJsonOnly<T>(IDictionary<string, T>? content)
    {
        if (content is null || !content.ContainsKey(Json))
            return;
        foreach (var type in content.Keys.Where(k => k != Json).ToList())
            content.Remove(type);
    }
}

/// <summary>
/// Describes a response that may be any of several image types (a stored picture is a PNG, JPEG or WebP, whichever Xbox or Halo gave)
/// as one, image/* (Program.cs): which one comes is the stored image's, not the caller's to choose, and one media type gives the
/// generated client one method per operation, not one a type. A response of a single image type stays as it is.
/// </summary>
public sealed class ImagesAsOneMediaTypeOperationFilter : IOpenApiOperationTransformer
{
    public const string AnyImage = "image/*";

    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        foreach (var response in operation.Responses?.Values.AsEnumerable() ?? [])
        {
            if (response.Content is not { Count: > 1 } content || !content.Keys.All(k => k.StartsWith("image/", StringComparison.OrdinalIgnoreCase)))
                continue;
            var media = content.Values.First();
            content.Clear();
            content[AnyImage] = media;
        }
        return Task.CompletedTask;
    }
}

/// <summary>
/// Names query parameters as the API's JSON names its properties (its naming policy, camelCase) (Program.cs): an action
/// that binds its query to a class (a list's paging and filters) would otherwise list them by property name, PascalCase,
/// and the generated client would send them so. Binding ignores case either way; the URLs stay the ones the client always
/// sent (and index.html fetches early).
/// </summary>
public sealed class JsonNamedQueryParametersFilter(IOptions<JsonOptions> json) : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        if (json.Value.JsonSerializerOptions.PropertyNamingPolicy is not { } naming)
            return Task.CompletedTask;
        foreach (var parameter in operation.Parameters?.OfType<OpenApiParameter>() ?? [])
        {
            if (parameter.In == ParameterLocation.Query && parameter.Name is { Length: > 0 } name)
                parameter.Name = naming.ConvertName(name);
        }
        return Task.CompletedTask;
    }
}

/// <summary>
/// Adds the hubs' payloads to the document's schemas (Program.cs): what the hubs' methods take and answer and their
/// receivers are sent, and the live updates' payloads LiveHub sends as JSON (LiveSnapshots.Types), so the client's models
/// have them too and the typed SignalR client (src/generated/signalr) uses the same models as the REST one.
/// </summary>
public sealed class HubSchemasDocumentFilter : IOpenApiDocumentTransformer
{
    public async Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        document.Workspace ??= new();
        foreach (var type in PayloadTypes(typeof(HubSchemasDocumentFilter).Assembly).Concat(GrifballWebApp.Application.Live.LiveSnapshots.Types))
            Register(document, await context.GetOrCreateSchemaAsync(type, null, cancellationToken));
    }

    /// <summary>
    /// Adds a schema's components to the document and answers what refers to it. The generator does this for what an
    /// endpoint takes and answers, and only for that: <c>GetOrCreateSchemaAsync</c> hands back the schema unresolved,
    /// its nested ones still inline. This follows the generator's own (internal) walk.
    /// </summary>
    public static IOpenApiSchema Register(OpenApiDocument document, IOpenApiSchema input)
    {
        if (input is not OpenApiSchema schema)
            return input;

        IOpenApiSchema result = schema;
        if (schema.Metadata?.TryGetValue(GeneratorMetadata.SchemaId, out var value) == true && value is string { Length: > 0 } id)
        {
            if (schema.Properties is { Count: > 0 })
                schema.Type ??= JsonSchemaType.Object;
            var reference = new OpenApiSchemaReference(id, document);
            if (schema.Metadata.TryGetValue(GeneratorMetadata.RefDescription, out var description))
                reference.Description = description as string;
            if (!document.AddComponent<IOpenApiSchema>(id, schema))
                return reference;
            result = reference;
        }

        RegisterChildren(document, schema);
        return result;
    }

    private static void RegisterChildren(OpenApiDocument document, OpenApiSchema schema)
    {
        foreach (var (name, property) in schema.Properties?.ToList() ?? [])
        {
            var resolved = Register(document, property);
            var nullable = property is OpenApiSchema { Metadata: { } marks }
                && marks.TryGetValue(GeneratorMetadata.NullableProperty, out var isNullable) && isNullable is true;
            schema.Properties![name] = nullable
                ? new OpenApiSchema { OneOf = [new OpenApiSchema { Type = JsonSchemaType.Null }, resolved] }
                : resolved;
        }
        if (schema.Items is { } items)
            schema.Items = Register(document, items);
        if (schema.AdditionalProperties is { } additional)
            schema.AdditionalProperties = Register(document, additional);
        foreach (var union in new[] { schema.AllOf, schema.OneOf, schema.AnyOf })
        {
            for (var i = 0; i < union?.Count; i++)
                union[i] = Register(document, union[i]);
        }
    }

    /// <summary>
    /// What the assembly's hub and receiver interfaces' methods (their base interfaces' too) take and answer: a task's
    /// result and what a stream carries, either way, not the wrapper.
    /// </summary>
    public static List<Type> PayloadTypes(Assembly assembly)
        => assembly.GetTypes()
            .Where(t => t.IsInterface && (t.IsDefined(typeof(TypedSignalR.Client.HubAttribute), false) || t.IsDefined(typeof(TypedSignalR.Client.ReceiverAttribute), false)))
            .SelectMany(t => t.GetMethods().Concat(t.GetInterfaces().SelectMany(i => i.GetMethods())))
            .SelectMany(m => m.GetParameters().Select(p => p.ParameterType).Append(m.ReturnType))
            .Select(Carried)
            .Where(t => t != typeof(void) && t != typeof(CancellationToken))
            .Distinct()
            .ToList();

    /// <summary>The wrappers a hub method's result or argument comes in, around what goes over the wire.</summary>
    private static readonly Type[] Wrappers = [typeof(Task<>), typeof(ValueTask<>), typeof(IAsyncEnumerable<>), typeof(System.Threading.Channels.ChannelReader<>)];

    /// <summary>What a method's parameter or result carries, unwrapping every layer (a <c>Task&lt;ChannelReader&lt;T&gt;&gt;</c>'s T).</summary>
    private static Type Carried(Type type)
    {
        while (type.IsGenericType && Wrappers.Contains(type.GetGenericTypeDefinition()))
            type = type.GetGenericArguments()[0];
        return type == typeof(Task) || type == typeof(ValueTask) ? typeof(void) : type;
    }
}

/// <summary>
/// Which endpoints the OpenAPI document describes (Program.cs, ShouldInclude): the generator's default (an endpoint
/// of no group, or of the document's), without the hubs' page's own (TypedSignalR.Client.DevTools maps /signalr-dev/...
/// as minimal endpoints): it is a page, not the API, and the client would be generated a call for it.
/// </summary>
public static class OpenApiInclusion
{
    public static bool Includes(string documentName, Microsoft.AspNetCore.Mvc.ApiExplorer.ApiDescription api)
        => (api.GroupName is null || api.GroupName == documentName)
           && api.RelativePath?.StartsWith("signalr-dev", StringComparison.OrdinalIgnoreCase) != true;
}
