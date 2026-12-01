using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using IComDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace ERechnungCheck.Gui.Mail;

/// <summary>
/// Liest die beim Drag &amp; Drop aus Outlook gelieferten "virtuellen" Dateien.
/// Outlook uebergibt keinen Dateipfad, sondern die Formate FileGroupDescriptor(W)
/// (Dateinamen) und FileContents (Inhalt als IStream bzw. IStorage). Diese Klasse
/// entpackt die Inhalte in ein Zielverzeichnis.
///
/// Hinweis: reiner COM-Interop – auf der Zielmaschine testen.
/// </summary>
internal static class OutlookDataObject
{
    private const string CfDescriptorW = "FileGroupDescriptorW";
    private const string CfDescriptorA = "FileGroupDescriptor";
    private const string CfContents = "FileContents";

    public static bool HasDescriptor(System.Windows.Forms.IDataObject data)
        => data.GetDataPresent(CfDescriptorW) || data.GetDataPresent(CfDescriptorA);

    /// <summary>Entpackt alle virtuellen Dateien nach <paramref name="tempDir"/> und liefert deren Pfade.</summary>
    public static List<string> Extract(System.Windows.Forms.IDataObject data, string tempDir)
    {
        var result = new List<string>();
        var names = ReadNames(data);
        if (names.Count == 0) return result;

        Directory.CreateDirectory(tempDir);

        // Einfachster Fall: genau eine Datei, die als IStream vorliegt -> WinForms liefert sie direkt.
        if (names.Count == 1 && data.GetData(CfContents) is MemoryStream ms)
        {
            string only = UniquePath(tempDir, names[0]);
            File.WriteAllBytes(only, ms.ToArray());
            result.Add(only);
            return result;
        }

        if (data is not IComDataObject com) return result;

        for (int i = 0; i < names.Count; i++)
        {
            string dest = UniquePath(tempDir, names[i]);
            if (TryReadContents(com, i, dest)) result.Add(dest);
        }
        return result;
    }

    private static List<string> ReadNames(System.Windows.Forms.IDataObject data)
    {
        var names = new List<string>();
        bool wide = data.GetDataPresent(CfDescriptorW);
        if (data.GetData(wide ? CfDescriptorW : CfDescriptorA) is not MemoryStream msObj) return names;

        byte[] buf = msObj.ToArray();
        if (buf.Length < 4) return names;
        int count = BitConverter.ToInt32(buf, 0);

        // FILEGROUPDESCRIPTOR: UINT cItems; FILEDESCRIPTOR fgd[].
        // cFileName liegt bei Offset 72; FILEDESCRIPTORW = 592 Bytes, FILEDESCRIPTORA = 332 Bytes.
        int descSize = wide ? 592 : 332;
        const int nameOffset = 72;

        for (int i = 0; i < count; i++)
        {
            int start = 4 + i * descSize + nameOffset;
            if (start >= buf.Length) break;

            if (wide)
            {
                int len = 0;
                while (len < 260 && start + len * 2 + 1 < buf.Length)
                {
                    char c = BitConverter.ToChar(buf, start + len * 2);
                    if (c == '\0') break;
                    len++;
                }
                names.Add(System.Text.Encoding.Unicode.GetString(buf, start, len * 2));
            }
            else
            {
                int len = 0;
                while (len < 260 && start + len < buf.Length && buf[start + len] != 0) len++;
                names.Add(System.Text.Encoding.Default.GetString(buf, start, len));
            }
        }
        return names;
    }

    private static bool TryReadContents(IComDataObject com, int index, string dest)
    {
        var fe = new FORMATETC
        {
            cfFormat = (short)DataFormats.GetFormat(CfContents).Id,
            ptd = IntPtr.Zero,
            dwAspect = DVASPECT.DVASPECT_CONTENT,
            lindex = index,
            tymed = TYMED.TYMED_ISTREAM | TYMED.TYMED_ISTORAGE
        };

        STGMEDIUM medium;
        try { com.GetData(ref fe, out medium); }
        catch { return false; }

        try
        {
            switch (medium.tymed)
            {
                case TYMED.TYMED_ISTREAM:
                    WriteFromStream(medium.unionmember, dest);
                    return true;
                case TYMED.TYMED_ISTORAGE:
                    WriteFromStorage(medium.unionmember, dest);
                    return true;
                default:
                    return false;
            }
        }
        catch { return false; }
        finally { ReleaseStgMedium(ref medium); }
    }

    private static void WriteFromStream(IntPtr pStream, string dest)
    {
        if (pStream == IntPtr.Zero) return;
        var stream = (IStream)Marshal.GetObjectForIUnknown(pStream);
        try
        {
            stream.Stat(out STATSTG stat, 1 /* STATFLAG_NONAME */);
            int size = (int)stat.cbSize;
            byte[] buf = new byte[size];
            IntPtr read = Marshal.AllocCoTaskMem(sizeof(int));
            try { stream.Read(buf, size, read); }
            finally { Marshal.FreeCoTaskMem(read); }
            File.WriteAllBytes(dest, buf);
        }
        finally { Marshal.ReleaseComObject(stream); }
    }

    private static void WriteFromStorage(IntPtr pStorage, string dest)
    {
        if (pStorage == IntPtr.Zero) return;
        var src = (IStorage)Marshal.GetObjectForIUnknown(pStorage);
        IStorage? destStg = null;
        try
        {
            int hr = StgCreateDocfile(dest,
                STGM.CREATE | STGM.READWRITE | STGM.SHARE_EXCLUSIVE, 0, out destStg);
            if (hr != 0 || destStg is null) throw new IOException("StgCreateDocfile hr=0x" + hr.ToString("X8"));
            src.CopyTo(0, IntPtr.Zero, IntPtr.Zero, destStg);
            destStg.Commit(0);
        }
        finally
        {
            if (destStg is not null) Marshal.ReleaseComObject(destStg);
            Marshal.ReleaseComObject(src);
        }
    }

    private static string UniquePath(string dir, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) name = "outlook.bin";
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        string dest = Path.Combine(dir, name);
        int i = 1;
        while (File.Exists(dest))
        {
            string stem = Path.GetFileNameWithoutExtension(name);
            string ext = Path.GetExtension(name);
            dest = Path.Combine(dir, $"{stem}_{i++}{ext}");
        }
        return dest;
    }

    // ----------------------------------------------------------------- Interop

    [DllImport("ole32.dll")]
    private static extern int StgCreateDocfile(
        [MarshalAs(UnmanagedType.LPWStr)] string pwcsName, STGM grfMode, uint reserved, out IStorage ppstgOpen);

    [DllImport("ole32.dll")]
    private static extern void ReleaseStgMedium(ref STGMEDIUM pmedium);

    [Flags]
    private enum STGM : uint
    {
        READWRITE = 0x00000002,
        SHARE_EXCLUSIVE = 0x00000010,
        CREATE = 0x00001000
    }

    // IStorage – nur die benoetigten Methoden (CopyTo, Commit) sind korrekt deklariert;
    // die uebrigen Vtable-Slots sind Platzhalter in korrekter Reihenfolge.
    [ComImport, Guid("0000000b-0000-0000-C000-000000000046"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IStorage
    {
        void CreateStream_();      // 1
        void OpenStream_();        // 2
        void CreateStorage_();     // 3
        void OpenStorage_();       // 4
        void CopyTo(uint ciidExclude, IntPtr rgiidExclude, IntPtr snbExclude, IStorage pstgDest); // 5
        void MoveElementTo_();     // 6
        void Commit(uint grfCommitFlags); // 7
        void Revert_();            // 8
        void EnumElements_();      // 9
        void DestroyElement_();    // 10
        void RenameElement_();     // 11
        void SetElementTimes_();   // 12
        void SetClass_();          // 13
        void SetStateBits_();      // 14
        void Stat_();              // 15
    }
}
