using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using audiamus.aux.ex;
using AA = audiamus.aaxconv.lib.AudibleAppContentMetadata;
using static audiamus.aux.Logging;

namespace audiamus.aaxconv.lib {
  public class AaxFileItem : IEquatable<AaxFileItem>, IAudioQuality {
    public const string EXT_JPG = ".jpg";
    public const string EXT_PNG = ".png";
    public const string EXT_AAX = ".aax";
    public const string EXT_AA = ".aa";

    public string FileName { get; private set; }
    public bool HasExtAA { get; private set; }
    public bool IsAA { get; internal set; }
    public long FileSize { get; internal set; }
    public DateTime FileDate { get; internal set; }
    public string BookTitle { get; internal set; }
    private string[] _authors;
    public string [] Authors {
      get => _authors;
      internal set => _authors = filterAuthors (value);
    }
    public string Author => Authors.Combine (); 
    public string [] Narrators { get; internal set; }
    public string Narrator => Narrators.Combine ();
    public TimeSpan Duration { get; internal set; }
    public string Abstract { get; internal set; }
    public string Genre { get; internal set; }
    public byte[] Cover { get; internal set; }
    public string CoverExt { get; internal set; }
    public string Publisher { get; internal set; }
    public DateTime? PublishingDate { get; internal set; }
    public string Copyright { get; internal set; }
    public uint Channels { get; internal set; }
    public uint SampleRate { get; internal set; }
    public uint AvgBitRate { get; internal set; }
    public uint NumChapters { get; set; }
    public bool Converted { get; set; }
    public CustomTagFileNames CustomNames { get; set; }
    internal AA.AsinJsonFile ContentMetadataFile { get; set; }
    internal AA.AsinJsonFile SimsBySeriesFile { get; set; }

    public AaxFileItem (string path) {
      FileName = path;
      string ext = Path.GetExtension (path).ToLowerInvariant ();
      HasExtAA = ext == EXT_AA;
      var fi = new FileInfo (path);
      FileSize = fi.Length;
      FileDate = fi.LastWriteTime;

      bool succ = TagAndFileNamingHelper.ReadMetaData (this);
      if (!succ) {
        Log (1, this, $"{path.SubstitUser ()}, error reading meta data");
        throw new IOException (path.SubstitUser ());
      }
    }

    public override string ToString () {
      return $"{Author} - {BookTitle}";
    }

    // Drop non-author entries (translators, editors, dummies) and duplicates.
    private static string[] filterAuthors (string[] authors) => CleanAuthors (authors);

    // Filters non-author entries, resolves aliases and removes duplicates.
    internal static string[] CleanAuthors (IEnumerable<string> authors) {
      if (authors is null)
        return null;

      var result = new List<string> ();
      var seen = new HashSet<string> ();
      foreach (string author in authors) {
        if (string.IsNullOrWhiteSpace (author) || isNonAuthor (author))
          continue;

        // Resolve aliases and remove duplicates, including spelling variants.
        string name = resolveAlias (author);
        if (!seen.Add (authorKey (name)))
          continue;

        result.Add (name);
      }
      return result.ToArray ();
    }

    private static bool isNonAuthor (string author) =>
      contains (author, "übersetzer") ||   // translator (de)
      contains (author, "translator") ||   // translator (en)
      contains (author, "editor") ||       // editor
      contains (author, "—") ||            // role suffix in JSON authors ("Name — Other", "Name — Narrator")
      contains (author, "–") ||            // role suffix with en dash
      _authorExclusions.Value.Contains (authorKey (author));  // Excluded dummy/junk entries

    private static bool contains (string s, string pattern) =>
      s.IndexOf (pattern, StringComparison.OrdinalIgnoreCase) >= 0;

    // Comparison key: ignores case, dots, hyphens and whitespace.
    internal static string authorKey (string author) {
      var sb = new StringBuilder ();
      foreach (char c in author) {
        if (char.IsLetterOrDigit (c))
          sb.Append (char.ToLowerInvariant (c));
      }
      return sb.ToString ();
    }

    // Aliases for author name variants from "AuthorAliases.txt" in the AppData directory.
    // Format per line: Canonical name = Variant 1; Variant 2
    // Example: J.R.R. Tolkien = J. R. R. Tolkien
    private static readonly Lazy<Dictionary<string, string>> _authorAliases =
      new Lazy<Dictionary<string, string>> (loadAuthorAliases);

    internal static IReadOnlyDictionary<string, string> AuthorAliases => _authorAliases.Value;

    private static string resolveAlias (string author) {
      string key = authorKey (author);
      return AuthorAliases.TryGetValue (key, out string canonical) ? canonical : author;
    }

    private static Dictionary<string, string> loadAuthorAliases () {
      var result = new Dictionary<string, string> (StringComparer.Ordinal);
      string file = Path.Combine (audiamus.aux.ApplEnv.LocalApplDirectory, "AuthorAliases.txt");
      try {
        if (!File.Exists (file))
          return result;

        foreach (string line in File.ReadAllLines (file)) {
          string l = line.Trim ();
          if (l.Length == 0 || l.StartsWith ("#") || l.StartsWith ("//"))
            continue;

          int pos = l.IndexOf ('=');
          if (pos <= 0)
            continue;

          string canonical = l.Substring (0, pos).Trim ();
          if (canonical.Length == 0)
            continue;

          foreach (string variant in l.Substring (pos + 1).Split (';')) {
            string v = variant.Trim ();
            if (v.Length > 0)
              result[authorKey (v)] = canonical;
          }
          result[authorKey (canonical)] = canonical;
        }
        Log (2, typeof (AaxFileItem), () => $"AuthorAliases: {result.Count} Einträge aus \"{file.SubstitUser ()}\"");
      } catch (Exception exc) {
        Log (1, typeof (AaxFileItem), () => $"AuthorAliases: {exc.ToShortString ()}");
      }
      return result;
    }

    // Exclusion list for dummy/junk entries from "AuthorExclusions.txt" (one entry per line).
    private static readonly Lazy<HashSet<string>> _authorExclusions =
      new Lazy<HashSet<string>> (loadAuthorExclusions);

    private static HashSet<string> loadAuthorExclusions () {
      var result = new HashSet<string> (StringComparer.Ordinal);
      string file = Path.Combine (audiamus.aux.ApplEnv.LocalApplDirectory, "AuthorExclusions.txt");
      try {
        if (!File.Exists (file))
          return result;

        foreach (string line in File.ReadAllLines (file)) {
          string l = line.Trim ();
          if (l.Length == 0 || l.StartsWith ("#") || l.StartsWith ("//"))
            continue;

          string key = authorKey (l);
          if (key.Length > 0)
            result.Add (key);
        }
        Log (2, typeof (AaxFileItem), () => $"AuthorExclusions: {result.Count} Einträge aus \"{file.SubstitUser ()}\"");
      } catch (Exception exc) {
        Log (1, typeof (AaxFileItem), () => $"AuthorExclusions: {exc.ToShortString ()}");
      }
      return result;
    }

    public bool Equals (AaxFileItem other) {
      //Check whether the compared objects reference the same data.
      if (Object.ReferenceEquals (this, other))
        return true;

      //Check whether any of the compared objects is null.
      if (other is null)
        return false;

      //Check whether the items' properties are equal.
      return string.Equals (this.FileName, other.FileName, StringComparison.InvariantCultureIgnoreCase);
    }

    public override int GetHashCode () {
      //Get hash code for the FileName field if it is not null.
      int hashFileName = FileName is null ? 0 : FileName.GetHashCode ();

      //Calculate the hash code for the product.
      return hashFileName;
    }

  }

}
