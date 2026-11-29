using System.ComponentModel;
using ModelContextProtocol.Server;

namespace Nala.McpCompatibility;

[McpServerToolType]
public sealed class SyntheticRecordTool
{
    [McpServerTool(Name = "read_synthetic_record", ReadOnly = true)]
    [Description("Read the fixed synthetic record used to verify connector compatibility.")]
    public static string Read() => "synthetic-record";
}
