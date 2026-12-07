using System.Numerics;
using BimGo.Format;
using BimGo.Scene;

if (args.Length != 2) { Console.Error.WriteLine("Expected input and output paths."); return 1; }
string staging = args[1] + "." + Guid.NewGuid().ToString("N") + ".tmp";
try
{
    using var input = new BinaryReader(File.OpenRead(args[0]));
    if (input.ReadString() != "BIMGO2024-2") throw new InvalidDataException("Wrong intermediate file version.");
    string title = input.ReadString();
    var vertices = new List<SceneVertex>();
    var indices = new List<uint>();
    var elements = new List<ElementRecord>();
    var links = new List<LinkInfo>();
    var linkIndexes = new Dictionary<string, int>(StringComparer.Ordinal);
    Aabb bounds = Aabb.Empty;
    int category = CategoryCatalog.Find(CategoryCatalog.KEY_OTHER).Index;
    while (input.ReadBoolean())
    {
        string linkKey = input.ReadString(), linkName = input.ReadString();
        int linkIndex = 0;
        if (linkKey.Length > 0 && !linkIndexes.TryGetValue(linkKey, out linkIndex))
        {
            linkIndex = links.Count + 1; linkIndexes.Add(linkKey, linkIndex);
            links.Add(new LinkInfo { Index=linkIndex, Name=linkName, Title=linkName, InstanceUniqueId=linkKey });
        }
        long id = input.ReadInt64();
        string uniqueId = input.ReadString(), name = input.ReadString(), categoryName = input.ReadString();
        int triangleCount = input.ReadInt32();
        if (triangleCount < 0 || triangleCount > 10000000) throw new InvalidDataException("Invalid triangle count.");
        int first = indices.Count;
        Aabb elementBounds = Aabb.Empty;
        for (int triangle = 0; triangle < triangleCount; triangle++)
        {
            Vector3 a = ReadPoint(input), b = ReadPoint(input), c = ReadPoint(input);
            Vector3 cross = Vector3.Cross(b - a, c - a);
            Vector3 normal = cross.LengthSquared() > 1e-16f ? Vector3.Normalize(cross) : Vector3.UnitZ;
            foreach (Vector3 point in new[] { a, b, c })
            {
                if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z)) throw new InvalidDataException("Non-finite geometry.");
                indices.Add((uint)vertices.Count);
                vertices.Add(new SceneVertex(point, normal, 0xffc8c8c8));
                elementBounds.Include(point); bounds.Include(point);
            }
        }
        if (triangleCount > 0) elements.Add(new ElementRecord { ElementId=id, UniqueId=uniqueId, Name=name, CategoryName=categoryName, CategoryIndex=category, FamilyType="", LevelName="", Link=linkIndex, Phase=PhaseRole.Unphased, OpaqueStart=first, OpaqueCount=triangleCount*3, Bounds=elementBounds, MoveBlockReason="Revit 2024 export is read-only" });
    }
    if (elements.Count == 0) throw new InvalidDataException("The view contained no exportable geometry.");
    bool[] loaded = new bool[CategoryCatalog.All.Count]; int[] counts = new int[loaded.Length];
    loaded[category] = true; counts[category] = elements.Count;
    var settings = new LaunchSettings { EnabledCategories = new List<string> { CategoryCatalog.KEY_OTHER } };
    var scene = new SceneData { ModelTitle=title, Vertices=vertices.ToArray(), Indices=indices.ToArray(), Elements=elements.ToArray(), Links=links.ToArray(), Levels=Array.Empty<LevelInfo>(), Bounds=bounds, CategoryLoaded=loaded, CategoryElementCounts=counts, Settings=settings, SourceView="Revit 2024 active 3D view" };
    if (!BimGoWriter.Write(staging, new BimGoDocument { Scene=scene }, new WriterInfo("BimGo Revit 2024 experimental export", "1.0"), FileKinds.EXPORT, out string error)) throw new InvalidOperationException(error);
    var read = BimGoReader.Read(staging, new LaunchSettings(), out string readError);
    if (read == null || read.Scene.Elements.Length != elements.Count || read.Scene.Links.Length != links.Count) throw new InvalidDataException("BimGo reader validation failed: " + readError);
    File.Move(staging, args[1], true);
    Console.WriteLine($"Exported {elements.Count} elements and {indices.Count / 3} triangles.");
    return 0;
}
catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
finally { try { if (File.Exists(staging)) File.Delete(staging); } catch { } }

static Vector3 ReadPoint(BinaryReader input) => new(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
