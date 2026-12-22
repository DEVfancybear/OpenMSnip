using AwAUI;
using AwAUI.Graphics;
using AwAUI.Imaging;
using OpenMSnip.Core;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Tests of the drawing of LaTeX formulas.</summary>
static class FormulaTests
{
    static readonly string[] s_sheet =
    [
        @"x = \frac{-b \pm \sqrt{b^2 - 4ac}}{2a}", @"\sum_{n=1}^{\infty} \frac{1}{n^2} = \frac{\pi^2}{6}", @"\int_0^\infty e^{-x^2}\,dx = \frac{\sqrt{\pi}}{2}", @"\lim_{x \to 0} \frac{\sin x}{x} = 1",
        @"\begin{pmatrix} a & b \\ c & d \end{pmatrix} \begin{bmatrix} 1 \\ 0 \end{bmatrix} = \begin{vmatrix} x & y \\ z & w \end{vmatrix}", @"f(x) = \begin{cases} x^2 & \text{if } x \ge 0 \\ -x & \text{otherwise} \end{cases}",
        @"\left( \frac{\partial^2 u}{\partial t^2} \right)_{\!n} = \left[ \sum_{i=0}^{N} \hat{x}_i \right]^{2}", @"\begin{aligned} a &= b + c \\ &= \frac{d}{e} - 1 \end{aligned}", @"\sqrt[3]{x + \sqrt{y}} \cdot \overline{AB} + \underline{z}",
        @"\alpha \beta \gamma \delta \epsilon \theta \lambda \mu \pi \sigma \phi \varphi \omega \Gamma \Delta \Omega", @"\mathbb{R} \subset \mathbb{C},\; \mathcal{L}\{f\},\; \mathfrak{g},\; \mathbf{v} \cdot \mathbf{w},\; \mathrm{d}x,\; \mathsf{Sf}\; \mathtt{tt}",
        @"\overbrace{1 + 2 + \cdots + n}^{n \text{ terms}} \quad \underbrace{a + b}_{= c}", @"A \xrightarrow{f \circ g} B \xleftarrow[n \to \infty]{} C \Rightarrow D \iff E", @"\vec{a} \times \vec{b},\; \dot{x},\; \ddot{x},\; \tilde{n},\; \bar{z},\; \widehat{xyz},\; \overrightarrow{AB}",
        @"\prod_{k=1}^{n} \left\{ \left| \frac{a_k}{b_k} \right| \right\} \otimes \bigoplus_i V_i", @"\binom{n}{k} = \frac{n!}{k!\,(n-k)!} \pmod{p}", @"\boxed{E = mc^2} \quad \cancel{x} \quad x \not= y \notin Z", @"{}^{14}_{6}\mathrm{C} \quad y''' + y'^2 = f_{i_j}^{k^l}",
        @"\begin{array}{c|cc} x & 1 & 2 \\ \hline y & 3 & 4 \end{array} \quad \left. \frac{df}{dx} \right|_{x=0}", @"\frac{1}{1 + \cfrac{1}{1 + \cfrac{1}{x}}} \quad {n \over m} \quad \oint_C \vec{F} \cdot d\vec{r} = \iint_S", @"\unknown{x} + \text{Tiếng Việt} + \text{if $a>0$}",
    ];

    public static void Run()
    {
        Test("formula: a sheet of common formulas is drawn", () =>
        {
            var formulas = s_sheet.Select(s => new MathFormula(s, 26)).ToList();
            var picture = Pixels.Render(new PixelSize(1500, 60 + formulas.Chunk(2).Sum(p => (int)p.Max(f => f.Size.Height) + 34)), 1, dc =>
            {
                float y = 24;
                foreach (var pair in formulas.Chunk(2))
                {
                    foreach (var (i, f) in pair.Index()) f.Paint(dc, new Point(24 + i * 740, y), 1, Color.Black, Color.Parse("#b91c1c"));
                    y += pair.Max(f => f.Size.Height) + 34;
                }
            }, Color.White);
            foreach (var (code, f) in s_sheet.Zip(formulas)) { Equal(!code.Contains("unknown"), f.IsComplete, code); True(f.Size.Width > 40 && f.Size.Height > 15 && f.Size.Width < 720, code + " has " + f.Size); }
            if (Output is not null) { Directory.CreateDirectory(Output); PngCodec.Save(picture, Path.Combine(Output, "formulas.png")); }
        });
        Test("formula: parts grow, move and take space as they should", () =>
        {
            static Size Of(string s) => new MathFormula(s, 20).Size;
            True(Of(@"\frac{a}{b}").Height > Of("a").Height * 2.5f); True(Of(@"\left(\frac{\frac{a}{b}}{c}\right)").Height > Of("(").Height * 2); Near(Of("(").Height, Of(@"\left(a\right)").Height, 0.5);
            True(Of(@"\sum_{i=1}^n").Height > Of(@"\textstyle\sum_{i=1}^n").Height * 1.3f, "limits above and below only in a displayed formula"); True(Of(@"\int").Height > Of(@"\textstyle\int").Height * 1.4f, "a large integral");
            True(Of("a=b").Width > Of("a{=}b").Width + 5, "a relation has space around it"); Near(Of("-b").Width, Of("{-}b").Width, 0.1);
            True(Of("x_{a_{b}}").Height > Of("x_a").Height); True(Of(@"\begin{matrix}a\\b\\c\end{matrix}").Height > Of(@"\begin{matrix}a\\b\end{matrix}").Height + 15);
            True(Of(@"\sqrt{\frac{a}{b}}").Width > Of(@"\frac{a}{b}").Width + 8); Near(Of("a b").Width, Of("ab").Width); Near(Of(@"a\quad b").Width, Of("ab").Width + 20, 0.1);
            Near(Of("$$x^2$$").Width, Of("x^2").Width, 0.1); True(Of(@"a \\ b").Height > Of("a").Height * 2, "lines without an environment");
        });
        Test("formula: broken, unknown and endless code is shown and never fails", () =>
        {
            foreach (var code in s_sheet) for (int i = 0; i <= code.Length; i++) { _ = new MathFormula(code[..i], 12); _ = new MathFormula(code[i..], 12); }
            foreach (var code in (string[])[@"\foo", @"\left", @"\begin{tikzpicture}\draw (0,0);\end{tikzpicture}"]) { var f = new MathFormula(code, 12); True(!f.IsComplete && f.Size.Width > 20, code); }
            foreach (var part in (string[])["{", @"\sqrt{", @"\hat", "x^{", @"\left(", @"\begin{matrix}", @"\frac", @"\displaystyle ", "^", "}", @"\text{$", "&", @"\\", @"\sqrt["]) _ = new MathFormula(string.Concat(Enumerable.Repeat(part, 900)), 12);
            Equal(0f, new MathFormula("", 12).Size.Width); True(!new MathFormula(new string('x', 50_000), 12).IsComplete);
        });
        Test("formula: brackets are put together from pieces at any height", () =>
        {
            foreach (var bracket in (string[])["(", "[", @"\{", "|", @"\langle"]) foreach (int rows in (int[])[2, 5, 12, 40])
            {
                // Pointed brackets have no pieces in the font and are stretched.
                var body = @"\begin{matrix}" + string.Join(@"\\", Enumerable.Repeat("a", rows)) + @"\end{matrix}";
                float plain = new MathFormula(body, 16).Size.Height, fenced = new MathFormula($@"\left{bracket}{body}\right.", 16).Size.Height;
                True(fenced >= plain * 0.89f && fenced < plain * 1.1f + 12, $"{bracket} with {rows} rows: {plain} > {fenced}");
            }
        });
    }
}
