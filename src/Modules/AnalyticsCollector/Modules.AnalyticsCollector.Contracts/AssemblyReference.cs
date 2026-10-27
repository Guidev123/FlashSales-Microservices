using System.Reflection;

namespace Modules.AnalyticsCollector.Contracts
{
    public static class AssemblyReference
    {
        public static readonly Assembly Assembly = Assembly.GetExecutingAssembly();
    }
}