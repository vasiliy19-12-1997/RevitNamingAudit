using System;
using System.Linq;

namespace A101.RevitNamingAudit
{
    public enum NavigationAction { OpenSchedule, SelectHosts }
    public sealed class NavigationRequest
    {
        public NavigationAction Action { get; private set; }
        public long ScheduleId { get; private set; }
        public long[] HostIds { get; private set; }
        public bool Automatic { get; private set; }
        public NavigationRequest(NavigationAction action, long scheduleId, long[] hostIds = null, bool automatic = false)
        {
            Action = action; ScheduleId = scheduleId;
            HostIds = (hostIds ?? new long[0]).Where(x => x > 0).Distinct().ToArray(); Automatic = automatic;
        }
    }
    // All callers run on the UI thread. A new request replaces a queued request before Revit executes it.
    public sealed class PendingNavigation
    {
        private NavigationRequest pending;
        public void Put(NavigationRequest request) { pending = request ?? throw new ArgumentNullException(nameof(request)); }
        public NavigationRequest Take() { var next = pending; pending = null; return next; }
        public void CancelAutomatic() { if (pending != null && pending.Automatic) pending = null; }
        public void Clear() { pending = null; }
    }
}
