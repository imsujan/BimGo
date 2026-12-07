using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Forms = System.Windows.Forms;

namespace BimGo2024Export
{
    [Transaction(TransactionMode.ReadOnly)]
    public sealed class Export : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            UIDocument ui = data.Application.ActiveUIDocument;
            if (ui == null || !(ui.ActiveView is View3D view) || view.IsTemplate)
            { TaskDialog.Show("BimGo export", "Open a model and activate a 3D view before exporting."); return Result.Cancelled; }
            var linkChoice = Forms.MessageBox.Show("Include all loaded top-level Revit link instances?\n\nLinked model geometry is exported in its placed position. Host view visibility, phase, section box, and linked-view settings are not applied to elements inside links; hidden or out-of-view geometry may be included. Nested and unloaded links are skipped.", "BimGo export: linked models", Forms.MessageBoxButtons.YesNoCancel, Forms.MessageBoxIcon.Question);
            if (linkChoice == Forms.DialogResult.Cancel) return Result.Cancelled;
            bool includeLinks = linkChoice == Forms.DialogResult.Yes;
            using (var dialog = new Forms.SaveFileDialog { Title="Export active 3D view to BimGo (experimental)", Filter="BimGo model (*.bimgo)|*.bimgo", DefaultExt="bimgo", AddExtension=true, OverwritePrompt=true, FileName=ui.Document.Title + ".bimgo" })
            {
                if (dialog.ShowDialog() != Forms.DialogResult.OK) return Result.Cancelled;
                string temp = Path.Combine(Path.GetTempPath(), "bimgo2024-" + Guid.NewGuid().ToString("N") + ".bin");
                try
                {
                    int count = 0, failures = 0, links = 0, unloaded = 0, nested = 0;
                    using (var output = new BinaryWriter(File.Create(temp)))
                    {
                        output.Write("BIMGO2024-2"); output.Write(ui.Document.Title);
                        var options = new Options { View=view, ComputeReferences=false, IncludeNonVisibleObjects=false };
                        foreach (Element element in new FilteredElementCollector(ui.Document, view.Id).WhereElementIsNotElementType())
                        {
                            if (element is RevitLinkInstance) continue;
                            if (element.Category == null || element.Category.CategoryType != CategoryType.Model) continue;
                            WriteElement(output, element, options, Transform.Identity, "", "", ref count, ref failures);
                        }
                        if (includeLinks)
                        {
                            foreach (RevitLinkInstance link in new FilteredElementCollector(ui.Document).OfClass(typeof(RevitLinkInstance)))
                            {
                                Document linked;
                                Transform placement;
                                string key, label;
                                try { linked = link.GetLinkDocument(); if (linked == null) { unloaded++; continue; } placement = link.GetTotalTransform(); key = link.UniqueId; label = link.Name; }
                                catch (Exception) { unloaded++; continue; }
                                links++;
                                var linkedOptions = new Options { DetailLevel=ViewDetailLevel.Medium, ComputeReferences=false, IncludeNonVisibleObjects=false };
                                foreach (Element element in new FilteredElementCollector(linked).WhereElementIsNotElementType())
                                {
                                    if (element is RevitLinkInstance) { nested++; continue; }
                                    if (element.Category == null || element.Category.CategoryType != CategoryType.Model) continue;
                                    WriteElement(output, element, linkedOptions, placement, key, label, ref count, ref failures);
                                }
                            }
                        }
                        output.Write(false);
                    }
                    if (count == 0) { message="No geometry found in the active view."; return Result.Failed; }
                    string writer = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "writer", "Writer.exe");
                    if (!File.Exists(writer)) throw new FileNotFoundException("BimGo writer missing", writer);
                    var start = new ProcessStartInfo(writer, "\"" + temp + "\" \"" + dialog.FileName + "\"") { UseShellExecute=false, CreateNoWindow=true, RedirectStandardError=true, RedirectStandardOutput=true };
                    using (Process process = Process.Start(start))
                    {
                        string error = process.StandardError.ReadToEnd(); string result = process.StandardOutput.ReadToEnd(); process.WaitForExit();
                        if (process.ExitCode != 0) throw new InvalidOperationException(error);
                        TaskDialog.Show("BimGo export", result + "\nLinked instances processed: " + links + "; unavailable links: " + unloaded + "; nested links skipped: " + nested + "; elements skipped after errors: " + failures + ".\n\nLinked geometry does not follow the host view's visibility, phases, or section box. Materials, rooms, parameters and live editing are not included.");
                    }
                    return Result.Succeeded;
                }
                catch (Exception ex) { message=ex.ToString(); TaskDialog.Show("BimGo export failed", ex.Message); return Result.Failed; }
                finally { try { File.Delete(temp); } catch { } }
            }
        }

        private static void WriteElement(BinaryWriter output, Element element, Options options, Transform placement, string linkKey, string linkName, ref int count, ref int failures)
        {
            var triangles = new List<XYZ>();
            string uniqueId, name, categoryName;
            long id;
            try
            {
                GeometryElement geometry = element.get_Geometry(options);
                if (geometry != null) Walk(geometry, placement, triangles);
                if (triangles.Count == 0) return;
                id = element.Id.Value; uniqueId = element.UniqueId ?? "";
                name = element.Name ?? ""; categoryName = element.Category.Name ?? "";
            }
            catch (Exception) { failures++; return; }
            output.Write(true); output.Write(linkKey ?? ""); output.Write(linkName ?? "");
            output.Write(id); output.Write(uniqueId); output.Write(name); output.Write(categoryName); output.Write(triangles.Count / 3);
            foreach (XYZ p in triangles) { output.Write((float)(p.X * 0.3048)); output.Write((float)(p.Y * 0.3048)); output.Write((float)(p.Z * 0.3048)); }
            count++;
        }

        private static void Walk(GeometryElement geometry, Transform transform, List<XYZ> points)
        {
            foreach (GeometryObject obj in geometry)
            {
                if (obj is GeometryInstance instance) { GeometryElement symbol = instance.GetSymbolGeometry(); if (symbol != null) Walk(symbol, transform.Multiply(instance.Transform), points); }
                else if (obj is Solid solid && solid.Faces.Size > 0) { foreach (Face face in solid.Faces) Add(face.Triangulate(), transform, points); }
                else if (obj is Mesh mesh) Add(mesh, transform, points);
            }
        }
        private static void Add(Mesh mesh, Transform transform, List<XYZ> points)
        {
            if (mesh == null) return;
            for (int i=0; i<mesh.NumTriangles; i++)
            {
                MeshTriangle triangle=mesh.get_Triangle(i);
                points.Add(transform.OfPoint(triangle.get_Vertex(0)));
                points.Add(transform.OfPoint(triangle.get_Vertex(transform.HasReflection ? 2 : 1)));
                points.Add(transform.OfPoint(triangle.get_Vertex(transform.HasReflection ? 1 : 2)));
            }
        }
    }
}
