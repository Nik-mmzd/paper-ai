using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.Repositories;

namespace PaperAi.Web.Platform;

/// <summary>
/// Keeps the keys of ASP.NET data protection in memory. They protect only the state of open interface pages, which a
/// restart loses anyway; by default ASP.NET would write them into the user's home folder (~/.aspnet on Linux).
/// </summary>
internal sealed class MemoryKeyRepository : IXmlRepository
{
    private readonly Lock _lock = new();
    private readonly List<XElement> _elements = [];

    /// <inheritdoc />
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        lock (_lock)
            return _elements.Select(e => new XElement(e)).ToList();
    }

    /// <inheritdoc />
    public void StoreElement(XElement element, string friendlyName)
    {
        lock (_lock)
            _elements.Add(new XElement(element));
    }
}
