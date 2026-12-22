using System.Xml;
using Microsoft.CodeAnalysis;

namespace AgentIde.Analysis;

internal static class ReferenceDocumentation
{
    public static IEnumerable<Hit> Find(Compilation compilation, string? query)
    {
        var pattern = query?.Trim('*');
        if (string.IsNullOrWhiteSpace(pattern))
            throw new ArgumentException(
                "Specify a type or member to search in reference XML files"
            );
        foreach (var reference in compilation.References.OfType<PortableExecutableReference>())
        {
            var path = Path.ChangeExtension(reference.FilePath, ".xml");
            if (!File.Exists(path))
                continue;
            using var reader = XmlReader.Create(
                path,
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }
            );
            while (reader.ReadToFollowing("member"))
            {
                var id = reader.GetAttribute("name");
                if (id == null || !id.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                    continue;
                var info = (IXmlLineInfo)reader;
                var location = new Hit(
                    Path.GetRelativePath(Environment.CurrentDirectory, path),
                    info.LineNumber,
                    info.LinePosition,
                    "Documentation",
                    id,
                    ""
                );
                using var subtree = reader.ReadSubtree();
                subtree.Read();
                yield return location with
                {
                    Documentation = subtree.ReadInnerXml().Trim(),
                };
            }
        }
    }
}
