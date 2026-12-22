# C# 15 Updated Memory Safety Model (Preview) In-Depth Reference

The .NET 11 SDK / C# 15 starts a language evolution spanning multiple versions ("Unsafe Evolution"), introducing a brand-new memory safety model as a **preview feature**.

**The core shift in design philosophy**:
- **Old model (default in C# 1.0–15)**: `unsafe` is tied to "whether pointer types/syntax appear"; `unsafe` on a method signature only grants permission to the method body and **doesn't pass any safety review obligation to callers**.
- **New model (Preview)**: `unsafe` is tied to "**operations that actually access unmanaged memory**" (holding a pointer isn't dangerous in itself; **dereferencing** is); `unsafe` on a method signature becomes a **caller contract (*requires-unsafe*)**, forcing callers either to propagate it further up or to "discharge" it within a validated safety boundary.

---

## 1. Enablement configuration matrix (two-layer switch + independent `AllowUnsafeBlocks`)

The memory safety preview is divided into **two independent layers**:

| Configuration item | Effect when enabled | `.csproj` configuration | File-based app directive |
| :--- | :--- | :--- | :--- |
| **Layer 1: syntax and pointer relaxations** | Allows safe code to declare pointers, `&`, `fixed`, `stackalloc -> T*`, `sizeof(T)`; unlocks the `unsafe(expr)` and `safe` keyword syntax | `<LangVersion>preview</LangVersion>` | `#:property LangVersion=preview` |
| **Layer 2: updated safety rules** | Enables *requires-unsafe* caller obligations, separates `unsafe` on method signatures from method bodies, requires `extern`/explicit-layout fields to be annotated `safe`/`unsafe`, and writes `[MemorySafetyRules]` into the assembly | `<Features>$(Features);updated-memory-safety-rules</Features>` | `#:property Features=$(Features);updated-memory-safety-rules` |
| **Independent switch: allow `unsafe` code** | Controls whether the `unsafe` keyword can be used in source code. Even if set to `false`, with layer 2 enabled, calling a *requires-unsafe* API is still blocked with an error | `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>` | `#:property AllowUnsafeBlocks=true` |

Full enablement example (`.csproj`):
```xml
<PropertyGroup>
  <TargetFramework>net11.0</TargetFramework>
  <LangVersion>preview</LangVersion>
  <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
  <Features>$(Features);updated-memory-safety-rules</Features>
</PropertyGroup>
```

> Note: Microsoft plans to provide a stable property, `<MemorySafetyRules>2</MemorySafetyRules>`, after the feature officially leaves preview. It isn't implemented in .NET 11; for now, use the `Features` flag above.

---

## 2. Old vs. new model comparison: which operations require an `unsafe` context?

| Operation | Old model (default) | New model (Preview) |
| :--- | :--- | :--- |
| Declaring pointer types (`int*`, `delegate*<void>`) | Requires `unsafe` | **Allowed in safe code** |
| Address-of operator `&x` | Requires `unsafe` | **Allowed in safe code** |
| `fixed` statement (pinning) | Requires `unsafe` | **Allowed in safe code** |
| Converting `stackalloc` to a pointer | Requires `unsafe` | **Allowed in safe code** |
| Using `sizeof(T)` on any unmanaged type | Requires `unsafe` | **Allowed in safe code** |
| Pointer dereference (`*p`), member access (`p->m`), element access (`p[i]`) | Requires `unsafe` | **Still requires `unsafe`** |
| Invoking a function pointer (`fnPtr(...)`) | Requires `unsafe` | **Still requires `unsafe`** |
| Accessing fixed-size buffer elements | Requires `unsafe` | **Still requires `unsafe`** |
| Calling a member marked with the `unsafe` modifier (*requires-unsafe*) | No requirement on the caller | **The caller must be in an `unsafe` context** |

```csharp
// Under <LangVersion>preview</LangVersion>, declaration, address-of, and fixed can all be done in safe code:
int number = 42;
int* ptr = &number;

int[] numbers = [10, 20, 30];
fixed (int* first = numbers)
{
    // A local unsafe block is needed only when actually reading or writing the memory the pointer refers to:
    unsafe
    {
        int head = *first;
    }
}
```

---

## 3. The `unsafe(expression)` expression

The C# 15 preview adds the expression-level `unsafe(expr)` for places where **an `unsafe { }` statement block can't syntactically be placed**, with the safety scope ending precisely at the closing parenthesis `)`:

1. **Field initializers**
2. **Constructor initializers (`: base(...)` / `: this(...)`)**
3. **`catch (...) when (...)` exception filters**
4. **Wrapping only the operand of `await`** (keeping the `await` itself in the safe context and wrapping only the call that produces the `Task` in `unsafe(...)`)

```csharp
class Header
{
    // A field initializer can't contain an unsafe { } block, but it can contain an unsafe(...) expression
    static readonly int Signature = unsafe(ReadSignature());

    static unsafe int ReadSignature()
    {
        unsafe
        {
            int rawValue = 0x1234;
            int* p = &rawValue;
            return *p;
        }
    }

    async Task LoadAsync(byte* nativeHandle)
    {
        // Only ReadAsync(nativeHandle) is in an unsafe context; the await itself is in the outer safe context
        var data = await unsafe(ReadAsync(nativeHandle));
    }

    static unsafe Task<byte[]> ReadAsync(byte* handle) => Task.FromResult(Array.Empty<byte>());
}
```

---

## 4. The *Requires-Unsafe* contract: Propagate vs Discharge

After `updated-memory-safety-rules` is enabled, `unsafe` on a member signature **no longer automatically establishes an unsafe context inside the method body**; it's dedicated to declaring that "the caller must satisfy the safety preconditions".

### 4.1 Propagate: when this method can't verify the preconditions
Add `unsafe` to the signature, wrap memory access in the method body with a separate `unsafe { }`, and record the audit rationale with `/// <safety>` and `// SAFETY:`:

```csharp
/// <summary>Reads a single byte from unmanaged memory.</summary>
/// <safety>
/// <paramref name="ptr"/> + <paramref name="offset"/> must point to a valid byte address that the caller has the right to read.
/// </safety>
public static unsafe byte ReadByte(nint ptr, int offset)
{
    byte* address = (byte*)ptr;
    unsafe
    {
        // SAFETY: relies on the caller preconditions declared in the <safety> block above.
        return address[offset];
    }
}
```

### 4.2 Discharge: building a safety boundary (unsafe boundary)
Keep the signature **without `unsafe`**, completely eliminate out-of-bounds/dangling risks through runtime bounds validation, perform the access in a local `unsafe` block internally, and expose a fully safe API:

```csharp
public static int SumBytes(byte[] source)
{
    ArgumentNullException.ThrowIfNull(source);

    fixed (byte* first = source)
    {
        unsafe
        {
            // SAFETY: the null check is done, and the loop upper bound is limited by source.Length of the pinned array.
            int total = 0;
            for (int i = 0; i < source.Length; i++)
            {
                total += first[i];
            }
            return total;
        }
    }
}
```

### 4.3 Tightened rules for the `unsafe` modifier
Under the updated model:
- You **can't** put the `unsafe` modifier on a **type declaration** (`unsafe class/struct`), a **static constructor**, a **finalizer**, or a **`delegate` declaration** (they have no caller that can take on the safety contract).
- **Types with an `unsafe` parameterless constructor and generic constraints (CS9376)**: They can't satisfy a `where T : new()` or `struct` constraint at a declaration site (such as a base class, field type, or type alias); however, they can satisfy it in an expression position, as in `unsafe { var box = new Box<NativeResource>(); }`.
- **`unsafe` fields**: When a type must maintain an invariant that the type system can't express, such as "the length the pointer points to equals `Length`", mark the field `private unsafe byte* _pointer;` (can be combined as `readonly unsafe`), forcing all writes to the field to be in `unsafe` blocks for centralized auditing.

---

## 5. The `safe` contextual keyword

The new model introduces the contextual keyword `safe` to make a safety attestation on declarations where **the compiler can't determine safety automatically and forces the developer to take an explicit stance** (it can't be used together with `unsafe`, and doesn't cancel out an outer `unsafe` block):

### 5.1 Mandatory annotation site one: `extern` and `[LibraryImport]` P/Invoke declarations

```csharp
[LibraryImport("libc")]
internal static safe partial int getpid(); // No pointers, returns a pure primitive; the author attests that the call is safe

[LibraryImport("libc", StringMarshalling = StringMarshalling.Utf8)]
internal static unsafe partial nint strlen(byte* str); // Dereferences a raw pointer; propagates unsafe to the caller
```
Omitting `safe`/`unsafe` is a compile error, which prevents "forgetting to review P/Invoke safety".

### 5.2 Mandatory annotation site two: instance fields of structs with explicit/extended layout or custom `Pack`/`Size` (CS9392)

In the following types, **all instance fields** (except static fields and constants; for auto-properties/events, annotate the property or event declaration) must explicitly specify `safe` or `unsafe`:
- `[StructLayout(LayoutKind.Explicit)]`
- `[ExtendedLayout]`
- `StructLayoutAttribute.Pack` or `StructLayoutAttribute.Size` is nonzero (even for `Sequential` or `Auto` layout)

---

## 6. Cross-assembly interoperability matrix

When different assemblies use different memory safety models, the compiler interoperates according to these rules:

| Caller model | Callee model | Interoperability behavior |
| :--- | :--- | :--- |
| **New model** | **New model** | The *requires-unsafe* marker is passed precisely in metadata; the caller must wrap the call in `unsafe` |
| **New model** | **Old model** | **Compatibility mode applies**: any member whose callee signature contains a pointer type is treated as *requires-unsafe*, preventing old pointer APIs from silently losing protection |
| **Old model** | **New model** | Compiled under the old pointer rules; if a *requires-unsafe* member in the new model has no pointers in its signature (for example, it only takes `nint`), callers using the old model can't recognize the new marker and might call it directly from safe code |
