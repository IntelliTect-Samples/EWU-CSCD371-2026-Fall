using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;

var builder = Host.CreateApplicationBuilder(args);

var services = builder.Services
    .AddSingleton<Db, CosmosDb>()
    .AddSingleton<TextWriter>(Console.Out)
    .AddSingleton<IValueProvider>(new MyValueProvider(24))
    .AddSingleton<Foo>()
    .BuildServiceProvider();
builder.Build();

var bar = new Bar();

var methods = typeof(Bar).GetMethods(
    BindingFlags.Public | 
    BindingFlags.NonPublic | 
    BindingFlags.Instance |
    BindingFlags.Static);

var methodDesc = methods.Where(m => m.GetCustomAttribute<DescriptionAttribute>() != null)
    .Select(m => m.GetCustomAttribute<DescriptionAttribute>()!.Name);

Console.WriteLine("Found " + methodDesc.Count() + " methods with DescriptionAttribute.");

foreach (var desc in methodDesc)
{
    Console.WriteLine("Method description: " + desc);
}

//var hidden = methods.Single(m => m.Name.Contains("Hidden"));
//Console.WriteLine("Hidden method: " + hidden.Name);

//hidden.Invoke(bar, null);

//Console.WriteLine("Bar has " + methods.Length + " methods.");
//foreach(var method in methods)
//{
//    Console.WriteLine("Method: " + method.Name);
//}

public class DescriptionAttribute(String Name) : Attribute
{
    public String Name { get; } = Name;
}

[Description("Class")]
class Bar
{
    [Description("Constructor")]
    public Bar()
    {
        Console.WriteLine("Default constructor");
    }

    public Bar([Description("Parameter")] int x)
    {
        Console.WriteLine("Constructor with int parameter: " + x);
    }

    [Description("Method")]
    public void DoStuff()
    {
        Log("Hello");
    }

    private void Log(string Message, [CallerLineNumber] int lineNumber = 0, [CallerMemberName] string memberName = "", [CallerFilePath] string fileName = "")
    {
        Console.WriteLine(Message + $"[{fileName}:{lineNumber}] - {memberName}");

    }


    private void HiddenMethod() 
    {
        Console.WriteLine("Can't find me!");
    }
}

/*
[Get("/request")]
[Produces("application/json")]
[ErrorResponse(404, "Not Found")]
public void GetRequest() {
}
*/
//var foo = services.GetRequiredService<Foo>();
//foo.DoStuff();

//var foo = new Foo( services.GetRequiredService<TextWriter>(),
//                  services.GetRequiredService<IValueProvider>(),
//                  services.GetRequiredService<Db>());

//var foo = new Foo();
//foo.DoStuff();

public interface Db
{
    void Save(int value);
    int Get();
}

public sealed class CosmosDb : Db
{
    public void Save(int value)
    {
    }

    public int Get()
    {
        return 42;
    }
}

public sealed class InMemoryDb : Db
{
    private int value = 42;
    public int Get()
    {
        return value;
    }

    public void Save(int value)
    {
        this.value = value;
    }
}

public interface IValueProvider
{
    int GetValue();
}

public sealed class MyValueProvider(int val) : IValueProvider
{
    public int GetValue()
    {
        return val;
    }
}

public class Foo(TextWriter writer, IValueProvider vp, Db db)
{
    public void DoStuff()
    {
        int a = vp.GetValue();
        int b = vp.GetValue();
        db.Save(a * b);
        writer.WriteLine("The answer is: " + a * b);
    }
}

public class ServiceLocator
{
    private Dictionary<Type, object> registry = new();

    public T Get<T>() where T : notnull
    {
        var obj = registry[typeof(T)];
        return (T)obj;
    }

    public bool TryGet<T>(out T obj) where T : notnull
    {
        obj = default!;

        if (registry.TryGetValue(typeof(T), out var res))
        {
            obj = (T)res;
            return true;
        }

        return false;
    }

    public void Set<T>(T obj) where T : notnull
    {
        registry[typeof(T)] = obj;
    }

    public void Clear()
    {
        registry.Clear();
    }
}
