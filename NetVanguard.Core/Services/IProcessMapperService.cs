using NetVanguard.Core.Models;

namespace NetVanguard.Core.Services
{
    public interface IProcessMapperService
    {
        /// <summary>Describes the process that has this number now. Its start time is null when there is none, or when Windows hides it.</summary>
        NetworkApplication ResolveApplication(int processId);

        /// <summary>True when the process has closed, even if Windows has given its number to another one.</summary>
        bool HasEnded(NetworkApplication application);
    }
}
