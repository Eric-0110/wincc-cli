using System;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

class Sink : ITypeLibImporterNotifySink {
  TypeLibConverter conv = new TypeLibConverter();
  string dir;
  public Sink(string dir) { this.dir = dir; }
  public void ReportEvent(ImporterEventKind k, int code, string msg) { }
  public Assembly ResolveRef(object typeLib) {
    ITypeLib tl = (ITypeLib)typeLib; IntPtr pa; tl.GetLibAttr(out pa);
    System.Runtime.InteropServices.ComTypes.TYPELIBATTR at = (System.Runtime.InteropServices.ComTypes.TYPELIBATTR)Marshal.PtrToStructure(pa, typeof(System.Runtime.InteropServices.ComTypes.TYPELIBATTR)); tl.ReleaseTLibAttr(pa);
    string name, doc, help; int ctx; tl.GetDocumentation(-1, out name, out doc, out ctx, out help);
    string path = Path.Combine(dir, "Interop." + name + ".dll");
    if (File.Exists(path)) return Assembly.LoadFrom(path);
    AssemblyBuilder ab = conv.ConvertTypeLibToAssembly(typeLib, path, TypeLibImporterFlags.None, this, null, null, null, null);
    ab.Save(Path.GetFileName(path)); return Assembly.LoadFrom(path);
  }
}
class T {
  [DllImport("oleaut32.dll", CharSet = CharSet.Unicode, PreserveSig = false)] static extern void LoadTypeLibEx(string file, int kind, out ITypeLib lib);
  static int Main(string[] a) {
    ITypeLib lib; LoadTypeLibEx(a[0], 2, out lib);
    string dir = Path.GetDirectoryName(Path.GetFullPath(a[1]));
    string outPath = Path.GetFullPath(a[1]);
    var conv = new TypeLibConverter();
    AssemblyBuilder ab = conv.ConvertTypeLibToAssembly(lib, outPath, TypeLibImporterFlags.None, new Sink(dir), null, null, null, null);
    ab.Save(Path.GetFileName(outPath));
    Console.WriteLine("wrote " + outPath);
    return 0;
  }
}

