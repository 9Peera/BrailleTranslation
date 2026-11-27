namespace ThaiBraille.Core.Segmentation;

/// <summary>Character trie for dictionary lookups (words, syllables, forced words).</summary>
public sealed class WordTrie
{
    private sealed class Node
    {
        public Dictionary<char, Node>? Next;
        public bool IsWord;
        public object? Payload;
    }

    private readonly Node _root = new();
    public int Count { get; private set; }

    public void Add(string word, object? payload = null)
    {
        if (string.IsNullOrEmpty(word)) return;
        var n = _root;
        foreach (var c in word)
        {
            n.Next ??= new Dictionary<char, Node>();
            if (!n.Next.TryGetValue(c, out var child)) n.Next[c] = child = new Node();
            n = child;
        }
        if (!n.IsWord) Count++;
        n.IsWord = true;
        n.Payload = payload ?? n.Payload;
    }

    public bool Contains(string word)
    {
        var n = _root;
        foreach (var c in word) { if (n.Next is null || !n.Next.TryGetValue(c, out n!)) return false; }
        return n.IsWord;
    }

    /// <summary>Yields (end index exclusive, payload) for every dictionary word starting at <paramref name="start"/>.</summary>
    public IEnumerable<(int End, object? Payload)> PrefixesAt(string text, int start, int limit)
    {
        var n = _root;
        for (int i = start; i < limit; i++)
        {
            if (n.Next is null || !n.Next.TryGetValue(text[i], out n!)) yield break;
            if (n.IsWord) yield return (i + 1, n.Payload);
        }
    }

    public static WordTrie FromFile(string path)
    {
        var t = new WordTrie();
        foreach (var raw in File.ReadLines(path))
        {
            var w = raw.Trim();
            if (w.Length == 0 || w.StartsWith('#')) continue;
            t.Add(w);
        }
        return t;
    }
}
