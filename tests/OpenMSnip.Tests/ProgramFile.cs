using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace OpenMSnip.Tests;

/// <summary>An executable file that has nothing but a version, as Windows shows it in the properties of a file.</summary>
static class ProgramFile
{
    public static byte[] Create(string version)
    {
        var metadata = new MetadataBuilder();
        metadata.AddModule(0, metadata.GetOrAddString("empty"), default, default, default);
        var file = new BlobBuilder();
        new ManagedPEBuilder(new PEHeaderBuilder(imageCharacteristics: Characteristics.ExecutableImage), new MetadataRootBuilder(metadata), new BlobBuilder(), nativeResources: new VersionResource(Version.Parse(version))).Serialize(file);
        return file.ToArray();
    }

    sealed class VersionResource(Version version) : ResourceSectionBuilder
    {
        protected override void Serialize(BlobBuilder b, SectionLocation location)
        {
            const uint folder = 0x80000000;
            // Three levels with one entry each: type "version", number 1, language.
            foreach (var (id, offset) in new[] { (16u, folder | 24), (1u, folder | 48), (0u, 72u) })
            {
                b.WriteBytes(0, 12); b.WriteUInt16(0); b.WriteUInt16(1);
                b.WriteUInt32(id); b.WriteUInt32(offset);
            }
            b.WriteInt32(location.RelativeVirtualAddress + 88); b.WriteUInt32(92); b.WriteUInt32(0); b.WriteUInt32(0);
            b.WriteUInt16(92); b.WriteUInt16(52); b.WriteUInt16(0); b.WriteUTF16("VS_VERSION_INFO\0"); b.WriteUInt16(0);
            uint high = (uint)(version.Major << 16 | version.Minor), low = (uint)version.Build << 16;
            foreach (var value in new uint[] { 0xFEEF04BD, 0x10000, high, low, high, low, 0x3Fu, 0u, 0x40004u, 1u, 0u, 0u, 0u }) b.WriteUInt32(value);
        }
    }
}
