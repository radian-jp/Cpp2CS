using System;
using System.Collections.Generic;
using System.Text;
using System.Collections.Concurrent;
using System.Diagnostics;

namespace CppAstWrapper
{
    internal class SourceCache
    {
        private static ConcurrentDictionary<string, string[]> _dicSources = new ConcurrentDictionary<string, string[]>();

        public static string[] ReadLines(string fileName)
        {
            if (_dicSources.TryGetValue(fileName, out var lines))
                return lines;

            try
            {
                lines = File.ReadAllLines(fileName);
                _dicSources.TryAdd(fileName, lines);
            }
            catch(Exception ex) 
            {
                Debug.WriteLine(ex.ToString());
            }
            return Array.Empty<string>();
        }
    }
}
