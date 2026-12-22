namespace OpenMSnip.Core;

/// <summary>A finite field with a Reed-Solomon decoder: 2^n numbers with a polynomial (Data Matrix, Aztec), or the numbers below a prime (PDF417).</summary>
sealed class GaloisField
{
    public static readonly GaloisField Bits4 = new(16, 0x13), Bits6 = new(64, 0x43), Bits8 = new(256, 0x12D), Bits10 = new(1024, 0x409), Bits12 = new(4096, 0x1069), Below929 = new(929, 0);

    readonly int[] _exp, _log;
    readonly int _size;
    readonly bool _prime;

    GaloisField(int size, int polynomial)
    {
        (_size, _prime, _exp, _log) = (size, polynomial == 0, new int[size * 2], new int[size]);
        for (int i = 0, x = 1; i < size - 1; i++)
        {
            (_exp[i], _log[x]) = (x, i);
            if (_prime) x = x * 3 % size;
            else if ((x <<= 1) >= size) x ^= polynomial;
        }
        for (int i = size - 1; i < _exp.Length; i++) _exp[i] = _exp[i - (size - 1)];
    }

    int Add(int a, int b) => _prime ? (a + b) % _size : a ^ b;
    int Subtract(int a, int b) => _prime ? (a + _size - b) % _size : a ^ b;
    int Multiply(int a, int b) => a == 0 || b == 0 ? 0 : _exp[_log[a] + _log[b]];
    int Divide(int a, int b) => a == 0 ? 0 : _exp[_log[a] + _size - 1 - _log[b]];

    int Evaluate(ReadOnlySpan<int> polynomial, int x)
    {
        int y = 0;
        for (int i = polynomial.Length - 1; i >= 0; i--) y = Add(Multiply(y, x), polynomial[i]);
        return y;
    }

    /// <summary>Corrects a message that is followed by its check numbers. False when it has too many errors.</summary>
    public bool Correct(Span<int> block, int check)
    {
        if (block.Length >= _size || check >= block.Length) return false;
        var syndromes = new int[check];
        if (Clean(block, syndromes)) return true;

        // Berlekamp-Massey. Polynomials are stored lowest power first.
        int[] locator = [1], old = [1];
        int length = 0, gap = 1, last = 1;
        for (int n = 0; n < check; n++)
        {
            int delta = syndromes[n];
            for (int i = 1; i <= length && i < locator.Length; i++) delta = Add(delta, Multiply(locator[i], syndromes[n - i]));
            if (delta == 0) { gap++; continue; }
            var next = new int[Math.Max(locator.Length, old.Length + gap)];
            locator.CopyTo(next, 0);
            int factor = Divide(delta, last);
            for (int i = 0; i < old.Length; i++) next[i + gap] = Subtract(next[i + gap], Multiply(old[i], factor));
            if (2 * length <= n) (old, length, last, gap) = (locator, n + 1 - length, delta, 1); else gap++;
            locator = next;
        }
        if (length * 2 > check) return false;

        var evaluator = new int[check];
        for (int i = 0; i < check; i++) for (int j = 0; j <= i && j < locator.Length; j++) evaluator[i] = Add(evaluator[i], Multiply(locator[j], syndromes[i - j]));
        var derivative = new int[locator.Length];
        for (int i = 1; i < locator.Length; i++) derivative[i - 1] = _prime ? i * locator[i] % _size : (i & 1) * locator[i];
        int found = 0;
        for (int power = 0; power < block.Length; power++)
        {
            int inverse = _exp[_size - 1 - power];
            if (Evaluate(locator, inverse) != 0) continue;
            int slope = Evaluate(derivative, inverse);
            if (slope == 0) return false;
            // The first root is a^1, so the error is -evaluator / derivative.
            block[^(power + 1)] = Add(block[^(power + 1)], Divide(Evaluate(evaluator, inverse), slope));
            found++;
        }
        return found == length && Clean(block, syndromes);
    }

    bool Clean(ReadOnlySpan<int> block, Span<int> syndromes)
    {
        bool clean = true;
        for (int i = 0; i < syndromes.Length; i++)
        {
            int sum = 0, root = _exp[i + 1];
            foreach (int b in block) sum = Add(Multiply(sum, root), b);
            syndromes[i] = sum;
            clean &= sum == 0;
        }
        return clean;
    }
}
