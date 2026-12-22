# C# 15 / .NET 11 Breaking Changes and Upgrade Migration Checklist

This checklist is compiled from the official `dotnet/roslyn` document "Compiler Breaking Changes - DotNet 11" (covering all compiler breaking changes after .NET 10.0.100 up to .NET 11.0.100 / Visual Studio 2026). Use it to quickly locate and fix compile errors when upgrading a project to `net11.0` / C# 15.

---

## 1. Contextual keyword and syntax parsing changes

### 1.1 `with(...)` in collection expressions (VS 2026 18.4 / C# 15)
- **Change**: With `LangVersion >= 15`, `with(...)` in a collection expression is always parsed as collection construction arguments, no longer as a call to a method named `with`.
- **Fix**: Escape the method call with `@with(...)`.
```csharp
// ❌ C# 15: tries to pass collection construction arguments to object[]; compile error
// object[] items = [with(x, y), z];

// ✅ Fix
object[] items = [@with(x, y), z];
```

### 1.2 `union` becomes a type declaration contextual keyword (VS 2026 18.10 / C# 15)
- **Change**: `union` followed by an identifier might be parsed as a union type declaration, causing existing field declarations of a type named `union` to report **CS9370**.
- **Fix**: Escape it as `@union` at the type declaration and references.
```csharp
class @union { }

class Holder
{
    @union _current; // ✅ instead of union _current;
}
```

### 1.3 `closed` becomes a type/member declaration contextual keyword (VS 2026 18.10 / C# 15)
- **Change**: Directly declaring a type or alias named `closed` reports **CS9380**; using `closed` as a type name in a member declaration position is parsed as a modifier and reports **CS1519**.
- **Fix**: Escape it as `@closed` at declarations and references.
```csharp
class @closed { }

class Holder
{
    @closed _current; // ✅ instead of closed _current;
}
```

### 1.4 Parsing fix for `(X.Y) when` in `switch` expression arms (VS 2026 18.4)
- **Change**: `x switch { (X.Y) when a > b => ... }` used to be incorrectly parsed as the cast `(X.Y)when`; it's now correctly parsed as the constant pattern `(X.Y)` + a `when` guard clause. This is generally a positive fix; only rare, odd code that casts a constant named `when` is affected.

---

## 2. Safe context and stricter semantics changes

### 2.1 Narrowed *safe-context* for `Span<T>` / `ReadOnlySpan<T>` collection expressions (VS 2026 18.3)
- **Change**: To strictly follow the C# 12 specification, the *safe-context* of a collection expression targeting `Span<T>` or `ReadOnlySpan<T>` is corrected from *function-member* to ***declaration-block***. Creating a `Span<T>` collection expression in a loop body or inner block and assigning it to an outer `scoped Span<T>` variable is now an error!
- **Fix** (choose one):
```csharp
// ❌ Compile error on .NET 11
scoped Span<int> s1 = default;
foreach (var x in new[] { 1, 2 })
{
    Span<int> items = [x];
    if (x == 1) s1 = items; // Error: the safe-context of items is limited to the foreach block
}

// ✅ Fix A: use an array type instead (heap allocation; converts implicitly to Span<T>)
scoped Span<int> s1 = default;
foreach (var x in new[] { 1, 2 })
{
    int[] items = [x];
    if (x == 1) s1 = items;
}

// ✅ Fix B: lift the Span collection expression to the outer scope
scoped Span<int> s1 = default;
Span<int> items = [0];
foreach (var x in new[] { 1, 2 })
{
    items[0] = x;
    if (x == 1) s1 = items;
}
```

### 2.2 `nameof(this.Member)` / `nameof(base.Member)` disallowed in attributes (VS 2026 18.3 / .NET 10.0.200+)
- **Change**: C# 12 mistakenly allowed `nameof(this.P)` in attributes; it's now disallowed per the specification.
- **Fix**: Remove the `this.` or `base.` qualifier.
```csharp
class Service
{
    public string Name { get; set; } = "";

    // [Obsolete(nameof(this.Name))] // ❌ Now disallowed
    [Obsolete(nameof(Name))]         // ✅ Correct
    public void Run() { }
}
```

### 2.3 Dynamic `&&` / `||` with an interface type as the left operand is a compile-time error (VS 2026 18.3)
- **Change**: `I1 x; dynamic y; _ = x && y;` used to throw `RuntimeBinderException` only at run time; it now reports compile error **CS7083** directly.
- **Fix**: Explicitly convert the left operand to a concrete class type, `(C1)x && y`, or `(dynamic)x && y`.

### 2.4 `ref readonly` synthesized delegates and local functions require `InAttribute` to exist (VS 2026 18.3)
- **Change**: When you use `var d = ref readonly int () => ref x;` or a `ref readonly` local function, the compiler requires the target framework to include `System.Runtime.InteropServices.InAttribute`. Minimal projects without a standard library (bare-metal/custom corlib) might report **CS0518**.
- **Fix**: Make sure you reference an assembly that defines `System.Runtime.InteropServices.InAttribute`.

---

## 3. Early warnings for preview / C# 16 (triggered only when `preview` is enabled)

If `<LangVersion>preview</LangVersion>` is enabled in a .NET 11 project (or you upgrade to C# 16), also note the following changes related to the memory safety evolution:

1. **Lambda overload ambiguity (CS0121) caused by pointer types becoming legal**:
   - Previously, in a safe context, `M(unsafe delegate void F1(int* x))` wasn't usable, so the lambda `M(x => { })` automatically bound to `M(delegate void F2(int x))`; now both are candidates, and CS0121 is reported.
   - **Fix**: Annotate the lambda parameter type explicitly, `M((int x) => { })`.
2. **`safe` becomes a member modifier contextual keyword**:
   - If a custom type named `safe` is used as a method return type (such as `safe M1()`), change it to `@safe M1()`.
3. **More members involving pointers now require `unsafe` (CS9363)**:
   - For example, calling `public unsafe int this[int* x]` as `c[null]` was missed by the check in C# 15; in preview/C# 16 it reports CS9363 and must be changed to `unsafe(c[null])`.

---

## 4. Action checklist for upgrading a project to C# 15 / .NET 11

1. **Confirm the SDK version**: Run `dotnet --version` to confirm that the `.NET 11.0.100` SDK or later is installed.
2. **Update the target framework**: Update `<TargetFramework>` in the `.csproj` to `net11.0` (C# 15 is the automatic default, so there's no need to write `<LangVersion>latest</LangVersion>` manually; only libraries that multi-target older frameworks need to write `<LangVersion>15</LangVersion>` explicitly).
3. **Run a baseline build and fix breaking changes**: Run `dotnet build`, and follow sections 1 and 2 of this document to troubleshoot issues such as the `Span<T>` safe context, `@with`/`@union`/`@closed`, and `nameof(this.)` in attributes.
4. **Configure analyzers and code style**: Confirm `csharp_style_prefer_labeled_jump_statements = true` (`IDE0410`) in `.editorconfig`.
5. **Adopt new C# 15 features incrementally**:
   - First, use `[with(capacity: ...)]` / `[with(comparer)]` to clean up existing `new List<T>(cap) { ... }` and `new HashSet<T>(cmp) { ... }`;
   - Use labeled `break`/`continue` to clean up the flags and `goto` statements flagged by `IDE0410`;
   - Review your domain model: use `union` for combinations of external types, and `closed record class` + `sealed` leaves for internal closed ADTs, together with .NET 11 `System.Text.Json` to reduce serialization boilerplate.
