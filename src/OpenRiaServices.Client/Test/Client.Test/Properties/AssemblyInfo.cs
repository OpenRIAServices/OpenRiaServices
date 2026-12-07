using System.Reflection;
using System.Runtime.InteropServices;

// General Information about an assembly is controlled through the following 
// set of attributes. Change these attribute values to modify the information
// associated with an assembly.
[assembly: AssemblyCulture("")]

// Setting ComVisible to false makes the types in this assembly not visible 
// to COM componenets.  If you need to access a type in this assembly from 
// COM, set the ComVisible attribute to true on that type.
[assembly: ComVisible(false)]

// The following GUID is for the ID of the typelib if this project is exposed to COM
[assembly: Guid("5f70aa3c-4fb7-4c9e-8c07-4c1ec651ff8e")]

#if NETFRAMEWORK
// XML payloads use DataContractSerializer; avoid traversing .NET Framework's internal XML serialization types.
[assembly: PolyType.TypeShapeExtension(typeof(System.Xml.Linq.XElement), Kind = PolyType.TypeShapeKind.None)]
#endif
