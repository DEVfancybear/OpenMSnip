using System.Buffers;

namespace OpenMSnip.Core;

/// <summary>A finite field with a Reed-Solomon decoder: 2^n numbers with a polynomial (QR, Data Matrix, Aztec), or the numbers below a prime (PDF417).</summary>
sealed class GaloisField
{
    /// <summary>The check numbers of QR codes begin with the root a^0, those of all others with a^1.</summary>
    public static readonly GaloisField Qr = new(256, 0x11D, 0);
    public static readonly GaloisField Bits4 = new(16, 0x13), Bits6 = new(64, 0x43), Bits8 = new(256, 0x12D), Bits10 = new(1024, 0x409), Bits12 = new(4096, 0x1069), Below929 = new(929, 0);

    readonly int[] _exp, _log;
    readonly int _size, _first;
    readonly bool _prime;

    GaloisField(int size, int polynomial, int first = 1)
    {
        (_size, _first, _prime, _exp, _log) = (size, first, polynomial == 0, new int[size * 2], new int[size]);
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
    public int Exp(int power) => _exp[power];
    public int Multiply(int a, int b) => a == 0 || b == 0 ? 0 : _exp[_log[a] + _log[b]];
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
        var memory = ArrayPool<int>.Shared.Rent(6 * (check + 1));
        bool right = Correct(block, check, memory.AsSpan(0, 6 * (check + 1)));
        ArrayPool<int>.Shared.Return(memory);
        return right;
    }

    bool Correct(Span<int> block, int check, Span<int> memory)
    {
        memory.Clear();
        // No polynomial has a higher power than the number of the check numbers. They are stored lowest power first.
        int size = check + 1;
        Span<int> syndromes = memory[..check], locator = memory.Slice(size, size), old = memory.Slice(2 * size, size), next = memory.Slice(3 * size, size), evaluator = memory.Slice(4 * size, size), derivative = memory.Slice(5 * size, size);
        if (Clean(block, syndromes)) return true;

        // Berlekamp-Massey.
        locator[0] = old[0] = 1;
        int length = 0, gap = 1, last = 1;
        for (int n = 0; n < check; n++)
        {
            int delta = syndromes[n];
            for (int i = 1; i <= length; i++) delta = Add(delta, Multiply(locator[i], syndromes[n - i]));
            if (delta == 0) { gap++; continue; }
            locator.CopyTo(next);
            int factor = Divide(delta, last);
            for (int i = 0; i + gap < size; i++) next[i + gap] = Subtract(next[i + gap], Multiply(old[i], factor));
            var free = locator;
            if (2 * length <= n)
            {
                (length, last, gap) = (n + 1 - length, delta, 1);
                free = old;
                old = locator;
            }
            else gap++;
            locator = next;
            next = free;
        }
        if (length * 2 > check) return false;

        locator = locator[..(length + 1)];
        for (int i = 0; i < check; i++) for (int j = 0; j <= Math.Min(i, length); j++) evaluator[i] = Add(evaluator[i], Multiply(locator[j], syndromes[i - j]));
        for (int i = 1; i < locator.Length; i++) derivative[i - 1] = _prime ? i * locator[i] % _size : (i & 1) * locator[i];
        int found = 0;
        for (int power = 0; power < block.Length; power++)
        {
            int inverse = _exp[_size - 1 - power];
            if (Evaluate(locator, inverse) != 0) continue;
            int slope = Evaluate(derivative, inverse);
            if (slope == 0) return false;
            // The error is -evaluator / derivative for the first root a^1, and one power more for a^0.
            block[^(power + 1)] = Add(block[^(power + 1)], Multiply(_exp[power * (1 - _first)], Divide(Evaluate(evaluator, inverse), slope)));
            found++;
        }
        return found == length && Clean(block, syndromes);
    }

    bool Clean(ReadOnlySpan<int> block, Span<int> syndromes)
    {
        bool clean = true;
        for (int i = 0; i < syndromes.Length; i++)
        {
            int sum = 0, root = _exp[i + _first];
            foreach (int b in block) sum = Add(Multiply(sum, root), b);
            syndromes[i] = sum;
            clean &= sum == 0;
        }
        return clean;
    }
}
