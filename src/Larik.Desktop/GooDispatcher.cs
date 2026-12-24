using Goo;
using Larik.Application;

namespace Larik.Desktop;

internal sealed class GooDispatcher : IUiDispatcher
{
    public void Post(Action action) => Goo.Application.Post(action);
}
