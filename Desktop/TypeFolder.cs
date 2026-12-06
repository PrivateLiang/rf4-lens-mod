using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace RF4Lens;

// Index names on demand from the user's selected binding directory; do not
// execute, redistribute, or persist the assemblies or their contents.
internal sealed class TypeFolder(string folder)
{
    readonly Lazy<Task<Dictionary<string,List<string>>>> files=new(()=>Task.Run(()=>{
        var found=new Dictionary<string,List<string>>(StringComparer.Ordinal);
        foreach(var path in Directory.EnumerateFiles(folder,"*.dll")){
            using var stream=File.OpenRead(path);
            try{
                using var pe=new PEReader(stream);if(!pe.HasMetadata)continue;
                var md=pe.GetMetadataReader();if(!md.IsAssembly)continue;var sig=new Sig(md);
                foreach(var h in md.TypeDefinitions){
                    var full=sig.Def(h);if(!found.TryGetValue(full,out var list))found[full]=list=[];
                    list.Add(path);
                }
            }catch(BadImageFormatException){/* Native or non-CLI file. */}
        }
        return found;
    }));
    internal async Task<IReadOnlyList<string>> Find(string full)=>(await files.Value).TryGetValue(full,out var list)?list:[];
}
