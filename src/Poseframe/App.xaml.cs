using System.Windows;

namespace Poseframe
{
    public partial class App : Application
    {
        internal static string InitialProject { get; private set; }
        protected override void OnStartup(StartupEventArgs e)
        {
            if (e.Args.Length == 1) InitialProject = e.Args[0];
            base.OnStartup(e);
        }
    }
}
