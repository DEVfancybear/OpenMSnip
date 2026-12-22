# C# 15 Non-virtual Static Interface Members on Older Runtimes In-Depth Reference

Before C# 15, even if an interface contained only the simplest non-virtual `static` helper methods or static constants/fields, the compiler rejected it with an error whenever the target framework didn't support default interface implementation (DIM, for example `.NET Framework 4.8`, `.NET Standard 2.0`, or older runtimes without DIM support).

**Starting with C# 15**, the compiler relaxes this restriction: **non-virtual static interface members** can be declared and called normally on older runtimes without DIM support, because a call to `IInterface.StaticMember(...)` is statically bound and doesn't depend on runtime virtual dispatch through an implementing type.

---

## 1. Syntax and typical usage

```csharp
// Compiles and runs normally even with a TargetFramework of netstandard2.0 or net48 (with <LangVersion>15</LangVersion>)!
public interface IMeasurement
{
    double Centimeters { get; }

    // Non-virtual static helper method
    public static double ToMeters(double centimeters) => centimeters / 100.0;

    // Non-virtual static property / constant / factory method
    public static double CentimetersPerMeter => 100.0;

    public static IMeasurement Zero { get; } = new FixedMeasurement(0);

    private sealed class FixedMeasurement(double cm) : IMeasurement
    {
        public double Centimeters { get; } = cm;
    }
}

// Called directly through the interface type, with no implementing class involved in dispatch
double meters = IMeasurement.ToMeters(250); // 2.5
IMeasurement zero = IMeasurement.Zero;
```

---

## 2. Supported and unsupported matrix (older runtimes / non-DIM targets)

| Interface member category | Available on older runtimes without DIM support (such as `net48` / `netstandard2.0`)? | Reason |
| :--- | :---: | :--- |
| Non-virtual `static` methods (`public` / `internal` / `private`) | **✅ Supported (new in C# 15)** | Static call; doesn't involve interface virtual table dispatch |
| Non-virtual `static` properties, static fields, static events, static constructors | **✅ Supported (new in C# 15)** | Belong directly to the interface type's metadata |
| `const` constants, nested types | **✅ Supported** | Compile-time or type metadata static members |
| Instance default interface implementations (DIM, instance members with a body) | **❌ Not supported** | Requires runtime support for virtual default dispatch on interfaces |
| `static abstract` / `static virtual` members | **❌ Not supported** | Requires a .NET 7+ runtime that supports static abstract interface dispatch |
| Interface members with `protected`, `protected internal`, or `private protected` modifiers | **❌ Not supported** | Still requires the runtime access check mechanism of a DIM-capable runtime |

---

## 3. Best practices for multi-targeted NuGet libraries

Authors of class libraries that need to target `net48;netstandard2.0;net11.0` at the same time often used to have to maintain a redundant companion static class for every interface (such as `IMeasurement` + `MeasurementHelper` or `Measurements`).

Now you only need to set the language version to `15` in the `.csproj` (or use the higher default version of the .NET 11 SDK with multi-targeting):

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFrameworks>netstandard2.0;net48;net11.0</TargetFrameworks>
    <LangVersion>15</LangVersion>
  </PropertyGroup>
</Project>
```

Then you can keep **contract definitions, default value singletons, and parsing/conversion factories** together in the same `interface`, which both simplifies API discoverability (a user who types `IMeasurement.` sees all the static helper capabilities) and keeps full compatibility with `.NET Framework` / `.NET Standard 2.0`.

### Things to note
- If you omit the access modifier on a **member with a body** in an interface, the default accessibility is **`private`** (unlike abstract members without a body, which are `public` by default), so for static helper methods exposed publicly, **write `public static` explicitly**.
- If a multi-targeted library needs to provide `static abstract` (generic math and so on) on `net11.0` while also providing static helper methods on `netstandard2.0`, you can use `#if NET7_0_OR_GREATER` conditional compilation to isolate the `static abstract` members, while keeping the common non-virtual `static` members in the unconditionally compiled region.
