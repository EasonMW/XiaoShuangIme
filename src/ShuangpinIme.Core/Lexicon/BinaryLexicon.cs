using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;

namespace ShuangpinIme.Core.Lexicon;

/// <summary>
/// Zero-GC-heap memory-mapped binary dictionary (XSLX v1).
/// Stores sorted Pinyin, Initials (简拼), and Wubi 86 tables in a flat binary file
/// and performs O(log N) binary search directly on mapped memory.
/// </summary>
internal sealed unsafe class BinaryLexicon : IDisposable
{
    private const uint Magic = 0x584C5358; // "XSLX"
    private const uint FormatVersion = 2;

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Header
    {
        public uint Magic;
        public uint Version;
        public long Fingerprint;
        public int PinyinKeyCount;
        public int PinyinEntryCount;
        public int InitialsKeyCount;
        public int InitialsEntryCount;
        public int WubiKeyCount;
        public int WubiEntryCount;
        public long StringPoolOffset;
        public long EntriesOffset;
        public long PinyinKeysOffset;
        public long InitialsKeysOffset;
        public long WubiKeysOffset;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct KeyRecord
    {
        public uint StrOffset;
        public ushort StrLen;
        public ushort Reserved;
        public uint FirstEntryIdx;
        public uint EntryCount;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct EntryRecord
    {
        public uint WordOffset;
        public ushort WordLen;
        public ushort Reserved;
        public float Freq;
    }

    private MemoryMappedFile? _mmf;
    private MemoryMappedViewAccessor? _accessor;
    private byte* _basePtr;
    private Header _header;

    public int PinyinEntryCount => _header.PinyinEntryCount;
    public int WubiEntryCount => _header.WubiEntryCount;
    public bool IsOpen => _basePtr != null;

    public static BinaryLexicon? TryOpen(string binPath, long expectedFingerprint)
    {
        if (!File.Exists(binPath)) return null;
        try
        {
            var fi = new FileInfo(binPath);
            if (fi.Length < sizeof(Header)) return null;

            var mmf = MemoryMappedFile.CreateFromFile(binPath, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
            var accessor = mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            byte* ptr = null;
            accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);

            var hdr = *(Header*)ptr;
            if (hdr.Magic != Magic || hdr.Version != FormatVersion || hdr.Fingerprint != expectedFingerprint)
            {
                accessor.SafeMemoryMappedViewHandle.ReleasePointer();
                accessor.Dispose();
                mmf.Dispose();
                return null;
            }

            return new BinaryLexicon
            {
                _mmf = mmf,
                _accessor = accessor,
                _basePtr = ptr,
                _header = hdr
            };
        }
        catch
        {
            return null;
        }
    }

    public static void Build(
        string binPath,
        long fingerprint,
        Dictionary<string, List<WordEntry>> pinyinMap,
        Dictionary<string, List<WordEntry>> initialsMap,
        Dictionary<string, List<WordEntry>> wubiMap)
    {
        string tmpPath = binPath + ".tmp";
        var stringPool = new MemoryStream(4 * 1024 * 1024);
        var entries = new List<EntryRecord>(pinyinMap.Count + wubiMap.Count);

        uint AddString(string s, out ushort byteLen)
        {
            uint offset = (uint)stringPool.Position;
            int maxBytes = Encoding.UTF8.GetByteCount(s);
            byteLen = (ushort)Math.Min(ushort.MaxValue, maxBytes);
            Span<byte> buf = maxBytes <= 256 ? stackalloc byte[maxBytes] : new byte[maxBytes];
            int written = Encoding.UTF8.GetBytes(s, buf);
            stringPool.Write(buf[..written]);
            return offset;
        }

        List<KeyRecord> BuildSection(Dictionary<string, List<WordEntry>> map, out int totalEntries)
        {
            var sortedKeys = new List<string>(map.Keys);
            sortedKeys.Sort(StringComparer.Ordinal);
            var keyRecords = new List<KeyRecord>(sortedKeys.Count);
            totalEntries = 0;

            foreach (var key in sortedKeys)
            {
                var list = map[key];
                if (list.Count == 0) continue;
                list.Sort((a, b) => b.BaseFreq.CompareTo(a.BaseFreq));

                uint keyOff = AddString(key, out ushort keyLen);
                uint firstIdx = (uint)entries.Count;
                for (int i = 0; i < list.Count; i++)
                {
                    uint wordOff = AddString(list[i].Text, out ushort wordLen);
                    entries.Add(new EntryRecord
                    {
                        WordOffset = wordOff,
                        WordLen = wordLen,
                        Freq = list[i].BaseFreq
                    });
                }
                keyRecords.Add(new KeyRecord
                {
                    StrOffset = keyOff,
                    StrLen = keyLen,
                    FirstEntryIdx = firstIdx,
                    EntryCount = (uint)list.Count
                });
                totalEntries += list.Count;
            }
            return keyRecords;
        }

        var pyKeys = BuildSection(pinyinMap, out int pyEntries);
        var initKeys = BuildSection(initialsMap, out int initEntries);
        var wbKeys = BuildSection(wubiMap, out int wbEntries);

        var hdr = new Header
        {
            Magic = Magic,
            Version = FormatVersion,
            Fingerprint = fingerprint,
            PinyinKeyCount = pyKeys.Count,
            PinyinEntryCount = pyEntries,
            InitialsKeyCount = initKeys.Count,
            InitialsEntryCount = initEntries,
            WubiKeyCount = wbKeys.Count,
            WubiEntryCount = wbEntries,
            StringPoolOffset = sizeof(Header)
        };

        hdr.EntriesOffset = hdr.StringPoolOffset + stringPool.Length;
        hdr.PinyinKeysOffset = hdr.EntriesOffset + (long)entries.Count * sizeof(EntryRecord);
        hdr.InitialsKeysOffset = hdr.PinyinKeysOffset + (long)pyKeys.Count * sizeof(KeyRecord);
        hdr.WubiKeysOffset = hdr.InitialsKeysOffset + (long)initKeys.Count * sizeof(KeyRecord);

        using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536))
        {
            fs.Write(new ReadOnlySpan<byte>(&hdr, sizeof(Header)));
            stringPool.Position = 0;
            stringPool.CopyTo(fs);

            var entrySpan = CollectionsMarshal.AsSpan(entries);
            if (entrySpan.Length > 0)
            {
                fixed (EntryRecord* pE = entrySpan)
                    fs.Write(new ReadOnlySpan<byte>(pE, entrySpan.Length * sizeof(EntryRecord)));
            }

            WriteKeySection(fs, pyKeys);
            WriteKeySection(fs, initKeys);
            WriteKeySection(fs, wbKeys);
        }

        File.Move(tmpPath, binPath, overwrite: true);
    }

    private static void WriteKeySection(FileStream fs, List<KeyRecord> keys)
    {
        var span = CollectionsMarshal.AsSpan(keys);
        if (span.Length == 0) return;
        fixed (KeyRecord* p = span)
            fs.Write(new ReadOnlySpan<byte>(p, span.Length * sizeof(KeyRecord)));
    }

    public void LookupPinyinExact(string key, List<WordEntry> dest, Dictionary<string, string> charShapes, int maxTake = 64) =>
        LookupExactSection(_header.PinyinKeysOffset, _header.PinyinKeyCount, key, dest, charShapes, maxTake);

    public void LookupInitialsExact(string key, List<WordEntry> dest, int maxTake = 25) =>
        LookupExactSection(_header.InitialsKeysOffset, _header.InitialsKeyCount, key, dest, null, maxTake);

    public void LookupWubiExact(string code, List<WordEntry> dest, int maxTake = 35) =>
        LookupExactSection(_header.WubiKeysOffset, _header.WubiKeyCount, code, dest, null, maxTake);

    public void LookupPinyinPrefix(string prefix, List<(string Key, WordEntry Entry)> dest, Dictionary<string, string> charShapes, int limit = 16) =>
        LookupPrefixSection(_header.PinyinKeysOffset, _header.PinyinKeyCount, prefix, dest, charShapes, limit);

    public void LookupWubiPrefix(string codePrefix, List<(string Code, WordEntry Entry)> dest, int limit = 25)
    {
        if (!IsOpen || string.IsNullOrEmpty(codePrefix)) return;

        if (!codePrefix.Contains('z'))
        {
            LookupPrefixSection(_header.WubiKeysOffset, _header.WubiKeyCount, codePrefix, dest, null, limit, skipExact: true);
            return;
        }

        // Wildcard 'z' search over Wubi keys
        KeyRecord* keys = (KeyRecord*)(_basePtr + _header.WubiKeysOffset);
        EntryRecord* entries = (EntryRecord*)(_basePtr + _header.EntriesOffset);
        byte* pool = _basePtr + _header.StringPoolOffset;
        int targetLen = codePrefix.Length;

        for (int i = 0; i < _header.WubiKeyCount && dest.Count < limit; i++)
        {
            if (keys[i].StrLen != targetLen) continue;
            byte* kPtr = pool + keys[i].StrOffset;
            bool match = true;
            for (int c = 0; c < targetLen; c++)
            {
                if (codePrefix[c] != 'z' && kPtr[c] != (byte)codePrefix[c]) { match = false; break; }
            }
            if (!match) continue;

            string codeStr = Encoding.UTF8.GetString(kPtr, targetLen);
            uint first = keys[i].FirstEntryIdx;
            uint cnt = keys[i].EntryCount;
            for (uint j = 0; j < cnt && dest.Count < limit; j++)
            {
                var er = entries[first + j];
                string word = Encoding.UTF8.GetString(pool + er.WordOffset, er.WordLen);
                dest.Add((codeStr, new WordEntry(word, er.Freq)));
            }
        }
    }

    private void LookupExactSection(long keysOffset, int keyCount, string key, List<WordEntry> dest, Dictionary<string, string>? charShapes, int maxTake)
    {
        if (!IsOpen || keyCount == 0 || string.IsNullOrEmpty(key)) return;

        int byteLen = Encoding.UTF8.GetByteCount(key);
        Span<byte> keyBytes = byteLen <= 128 ? stackalloc byte[byteLen] : new byte[byteLen];
        Encoding.UTF8.GetBytes(key, keyBytes);

        KeyRecord* keys = (KeyRecord*)(_basePtr + keysOffset);
        byte* pool = _basePtr + _header.StringPoolOffset;

        int lo = 0, hi = keyCount - 1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            var rec = keys[mid];
            var midSpan = new ReadOnlySpan<byte>(pool + rec.StrOffset, rec.StrLen);
            int cmp = midSpan.SequenceCompareTo(keyBytes);
            if (cmp == 0)
            {
                EntryRecord* entries = (EntryRecord*)(_basePtr + _header.EntriesOffset);
                int take = (int)Math.Min(rec.EntryCount, (uint)maxTake);
                for (int i = 0; i < take; i++)
                {
                    var er = entries[rec.FirstEntryIdx + (uint)i];
                    string word = Encoding.UTF8.GetString(pool + er.WordOffset, er.WordLen);
                    string? shape = (charShapes is not null && word.Length == 1 && charShapes.TryGetValue(word, out var sh)) ? sh : null;
                    dest.Add(new WordEntry(word, er.Freq, shape));
                }
                return;
            }
            if (cmp < 0) lo = mid + 1;
            else hi = mid - 1;
        }
    }

    private void LookupPrefixSection(
        long keysOffset, int keyCount, string prefix,
        List<(string Key, WordEntry Entry)> dest,
        Dictionary<string, string>? charShapes, int limit, bool skipExact = false)
    {
        if (!IsOpen || keyCount == 0 || string.IsNullOrEmpty(prefix)) return;

        int byteLen = Encoding.UTF8.GetByteCount(prefix);
        Span<byte> prefixBytes = byteLen <= 128 ? stackalloc byte[byteLen] : new byte[byteLen];
        Encoding.UTF8.GetBytes(prefix, prefixBytes);

        KeyRecord* keys = (KeyRecord*)(_basePtr + keysOffset);
        EntryRecord* entries = (EntryRecord*)(_basePtr + _header.EntriesOffset);
        byte* pool = _basePtr + _header.StringPoolOffset;

        // Lower-bound binary search
        int lo = 0, hi = keyCount;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            var midSpan = new ReadOnlySpan<byte>(pool + keys[mid].StrOffset, keys[mid].StrLen);
            if (midSpan.SequenceCompareTo(prefixBytes) < 0) lo = mid + 1;
            else hi = mid;
        }

        for (int i = lo; i < keyCount && dest.Count < limit; i++)
        {
            var rec = keys[i];
            var curSpan = new ReadOnlySpan<byte>(pool + rec.StrOffset, rec.StrLen);
            if (!curSpan.StartsWith(prefixBytes)) break;
            if (skipExact && curSpan.Length == prefixBytes.Length) continue;

            string keyStr = Encoding.UTF8.GetString(curSpan);
            uint cnt = Math.Min(rec.EntryCount, 2u);
            for (uint j = 0; j < cnt && dest.Count < limit; j++)
            {
                var er = entries[rec.FirstEntryIdx + j];
                string word = Encoding.UTF8.GetString(pool + er.WordOffset, er.WordLen);
                string? shape = (charShapes is not null && word.Length == 1 && charShapes.TryGetValue(word, out var sh)) ? sh : null;
                dest.Add((keyStr, new WordEntry(word, er.Freq, shape)));
            }
        }
    }

    public void Dispose()
    {
        if (_basePtr != null && _accessor is not null)
        {
            _accessor.SafeMemoryMappedViewHandle.ReleasePointer();
            _basePtr = null;
        }
        _accessor?.Dispose();
        _accessor = null;
        _mmf?.Dispose();
        _mmf = null;
    }
}
