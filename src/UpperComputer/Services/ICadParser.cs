using System.Collections.Generic;
using UpperComputer.Models;

namespace UpperComputer.Services
{
    /// <summary>Parses a drawing file into shapes in machine coordinates.</summary>
    public interface ICadParser
    {
        List<GeoShape> ParseFile(string path);
    }
}
