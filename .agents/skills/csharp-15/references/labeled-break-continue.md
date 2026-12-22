# C# 15 Labeled `break` and `continue` In-Depth Reference

C# 15 allows `break` and `continue` statements to specify the label of an enclosing statement, exiting or continuing a loop or `switch` at a specified level directly. This completely eliminates the tedious boolean flag variables and fragile `goto` patterns in deeply nested loops.

---

## 1. Syntax and basic usage

```csharp
outer: for (int row = 0; row < grid.Height; row++)
{
    for (int col = 0; col < grid.Width; col++)
    {
        var cell = grid[row, col];

        if (cell.IsBlocked)
        {
            // Skip the remaining columns of the current row and go straight to the next iteration of the outer for (executes row++)
            continue outer;
        }

        if (cell.IsGoal)
        {
            // Break directly out of the outer for loop
            break outer;
        }
    }
}
```

### Typical usage with a `switch` nested in a loop

```csharp
scan: foreach (var token in tokens)
{
    switch (token.Kind)
    {
        case TokenKind.Comment:
            continue scan; // Jump to the next token (a plain continue also works, but the label makes the intent clearer)

        case TokenKind.EndOfFile:
            break scan;    // A plain break only exits the switch; break scan exits the outer foreach directly!

        default:
            Process(token);
            break;         // Without a label, still exits only the nearest switch
    }
}
```

---

## 2. Precise language specification and boundary rules

1. **Valid target types**:
   - `break <label>;`: The target must be an **iteration statement** (`for`, `foreach`, `while`, `do`) or a **`switch` statement** that encloses the current position.
   - `continue <label>;`: The target must be an **iteration statement** (`for`, `foreach`, `while`, `do`) that encloses the current position; it **can't** target a `switch` statement.
   - Unlabeled `break;` / `continue;` keep their existing behavior and always apply to the nearest applicable inner statement.
2. **Immediate binding rule (core source of mistakes!)**:
   - Only the **embedded statement directly following the label** is labeled by that label.
   - In consecutive labels `a: b: while (cond) { ... }`, `b` labels the `while` statement, while `a` labels the inner labeled statement `b: while (...)` (which isn't an iteration statement or a `switch` statement).
   - Therefore, writing `break a;` or `continue a;` in the loop body is a **compile error**; only `break b;` / `continue b;` are valid.
3. **Label scope rules**:
   - Follows the existing C# label declaration space rules: duplicate labels can't be declared in the same block and its nested blocks; the target label must enclose the current `break`/`continue` statement.
   - Even if there's an ordinary label `foo: Console.WriteLine();` somewhere in the block, a later `break foo;` inside a loop still reports an error (it doesn't enclose the statement and isn't a loop/`switch`).
4. **Interaction rules with `try` / `finally`**:
   - When crossing one or more `try` blocks, the runtime **executes all intervening `finally` blocks in order from innermost to outermost**, and then jumps to the target point.
   - **Jumping out of a `finally` block is disallowed**: For a `break <label>;` / `continue <label>;` located inside a `finally`, the target must be inside the same `finally` block, otherwise a compile error is reported.
5. **Core advantages over `goto`**:
   - The same label can be reused by both `break outer;` and `continue outer;` (`goto` requires defining two labels, one before and one after, and `continue` also requires writing an ugly empty statement `NEXT: ;` at the end of the loop).
   - Maintenance won't break control flow by mistakenly inserting statements between a `goto` label and the loop.

---

## 3. Code analyzer rule `IDE0410` (automatic detection and refactoring)

The .NET 11 SDK has a built-in style rule, **IDE0410: Use labeled jump statement** (applies to C# 15+), which automatically identifies 3 legacy anti-patterns and offers a one-click fix:

### Configure `.editorconfig`

```ini
[*.cs]
# true by default; set the severity to suggestion or warning to drive a consistent team-wide migration
csharp_style_prefer_labeled_jump_statements = true
dotnet_diagnostic.IDE0410.severity = suggestion
```

### Pattern 1: `goto` jumping past the loop → `break <label>`

```csharp
// ❌ Triggers IDE0410
for (int x = 0; x < 10; x++)
{
    for (int y = 0; y < 10; y++)
    {
        if (x * y > 20)
            goto found;
    }
}
found:
Console.WriteLine("Done");

// ✅ Recommended in C# 15
found: for (int x = 0; x < 10; x++)
{
    for (int y = 0; y < 10; y++)
    {
        if (x * y > 20)
            break found;
    }
}
Console.WriteLine("Done");
```

### Pattern 2: `goto` jumping to an empty label at the end of the loop body → `continue <label>`

```csharp
// ❌ Triggers IDE0410
for (int i = 0; i < 10; i++)
{
    for (int j = 0; j < 10; j++)
    {
        if (j == 5)
            goto next;
    }
    next: ;
}

// ✅ Recommended in C# 15
next: for (int i = 0; i < 10; i++)
{
    for (int j = 0; j < 10; j++)
    {
        if (j == 5)
            continue next;
    }
}
```

### Pattern 3: Outer boolean flag propagated level by level → a single `break <label>`

```csharp
// ❌ Triggers IDE0410
bool found = false;
for (int i = 0; i < 10; i++)
{
    for (int j = 0; j < 10; j++)
    {
        if (i * j > 20)
        {
            found = true;
            break;
        }
    }
    if (found)
        break;
}

// ✅ Recommended in C# 15
search: for (int i = 0; i < 10; i++)
{
    for (int j = 0; j < 10; j++)
    {
        if (i * j > 20)
            break search;
    }
}
```

---

## 4. Engineering readability best practices

- **Use label names that express business meaning**: Prefer `rows:`, `packets:`, `scan:`, `batchLoop:`, and avoid meaningless `l1:`, `loop1:`.
- **When you should still extract a method**: If the nested loop body exceeds ~30 lines, or you need to carry complex state out after exiting, extracting a local function (`local function`) and returning the result directly with `return` is usually clearer; labeled `break`/`continue` is best suited to compact two-dimensional scans, state machine parsing, and early-exit validation.
