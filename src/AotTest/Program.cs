

using System.Diagnostics.CodeAnalysis;
using Nerdbank.MessagePack;
using OpenRiaServices.Client;
using OpenRiaServices.Client.DomainClients;
using Cities;
using PolyType;

Setup();

CityDomainContext context = new CityDomainContext();

Console.WriteLine("TEST: ValidateMethod");
var methodValidationContext = new MethodValidationContext(context.DomainClient);
methodValidationContext.Echo(5);
try
{
    methodValidationContext.Echo(42);
    throw new InvalidOperationException("Expected method validation to fail");
}
catch (System.ComponentModel.DataAnnotations.ValidationException ex)
{
    Console.WriteLine("Method validation failed as expected: " + ex.Message);
}

try
{
    Console.WriteLine("TEST: LoadAsync");
    var loadedCitites = await context.LoadAsync(context.GetCitiesQuery());

    foreach (var city in loadedCitites.Entities)
    {
        Console.WriteLine($"City: {city.Name}, State: {city.StateName}");
    }
    var city0 = context.Cities.FirstOrDefault();

    Console.WriteLine("TEST: InvokeAsync");
    Console.WriteLine(await context.EchoAsync("Hello, World!"));

    //Console.WriteLine(city0.StateName == await context.GetStateIfUserAsync(city0) ? "State name matches" : "State name does not match");

    Console.WriteLine("TEST: SubmitChanges");

    // Submit changes
    city0.ZoneID = 999;
    await context.SubmitChangesAsync();
    Console.WriteLine("Changes submitted successfully.");

    // Entity action
    Console.WriteLine("TEST: EntityAction");
    city0.AssignCityZone("New Zone");
    await context.SubmitChangesAsync();
    Console.WriteLine("Changes submitted successfully.");

    // TODO: Validation, EntityValidate
    //city.Validate();

}
catch (MessagePackSerializationException ex)
{
    Console.WriteLine("Load failed: " + ex.Message);
    throw;
}

catch (Exception ex)
{
    Console.WriteLine("Load failed: " + ex.Message);
    throw;
}

// DomainContext looks up the generated query method by name for validation.

// Needed for "ValidateMethod" call that in all GetXXXQuery methods
[DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, typeof(CityDomainContext))]
// Needed for reflection on the generated service contract interface, replace by adding parameter information to InvokeArgs/QueryArgs 
//[DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, typeof(CityDomainContext.ICityDomainServiceContract))]
static void Setup()
{
    var clientHandler = new HttpClientHandler();

    // Map enpoint names from WCF format to "FullName" format
    // We do this since all DomainContext were generated usign old WCF format
    Func<Uri, HttpClient> httpClientFactory = uri =>
    {
        HttpClient httpClient = new HttpClient(clientHandler, disposeHandler: false);

        // Remove ".svc/binary" from the URI
        const string toRemove = ".svc/binary/";
        string uriString = uri.AbsoluteUri;

        if (uriString.EndsWith(toRemove, StringComparison.Ordinal))
        {
            uri = new Uri(uriString.Remove(uriString.Length - toRemove.Length));
        }

        httpClient.BaseAddress = uri;
        return httpClient;
    };

    var msgPackSerializer = new MessagePackSerializer()
    {
    };

    DomainContext.DomainClientFactory = new MessagePackHttpDomainClientFactory(new Uri("http://localhost:5247/"), httpClientFactory, 
        PolyType.SourceGenerator.TypeShapeProvider_AotTest.Default,
        msgPackSerializer
        )
    {
        UseQueryHttpMethod = true,
        RequiresSecureEndpoint = false,
    };

    // Some values seems to no be deserialized correctly when using the default serializer settings.
    // 
    // DomainContext.DomainClientFactory = new BinaryHttpDomainClientFactory(new Uri("http://localhost:5247/"), httpClientFactory);
}

/// <summary>
/// Uses the same ValidateMethod call shape as generated code for operations with validation attributes.
/// </summary>
public sealed class MethodValidationContext : DomainContext
{
    public MethodValidationContext(DomainClient domainClient) : base(domainClient) { }

    public void Echo([System.ComponentModel.DataAnnotations.Range(1, 10)] int value)
    {
        Dictionary<string, object> parameters = new Dictionary<string, object>();
        parameters.Add("value", value);
        this.ValidateMethod(typeof(MethodValidationContext), "Echo", parameters);
    }

    protected override EntityContainer CreateEntityContainer() => new EmptyEntityContainer();

    private sealed class EmptyEntityContainer : EntityContainer { }
}
