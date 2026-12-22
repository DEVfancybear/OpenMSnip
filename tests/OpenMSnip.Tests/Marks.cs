using AwAUI;
using OpenMSnip.Core;

namespace OpenMSnip.Tests;

/// <summary>The box and the text of a mark whose kind the test knows.</summary>
static class Marks
{
    extension(Annotation mark)
    {
        public Rect Box => mark is Annotation.Label text ? text.Box : ((Annotation.Shape)mark).Box;
        public string Text => ((Annotation.Label)mark).Text;
    }
}
