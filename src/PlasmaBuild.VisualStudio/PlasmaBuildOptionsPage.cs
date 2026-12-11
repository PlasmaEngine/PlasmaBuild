using System.ComponentModel;
using Microsoft.VisualStudio.Shell;

namespace PlasmaBuild.VisualStudio;

public sealed class PlasmaBuildOptionsPage : DialogPage
{
    [Category("Build and Run")]
    [DisplayName("Build before run")]
    [Description("Always invoke PlasmaBuild's incremental build before F5 or Ctrl+F5.")]
    [DefaultValue(true)]
    public bool BuildBeforeRun { get; set; } = true;
}
