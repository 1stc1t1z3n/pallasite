using Pallasite.Game.Types;

namespace Pallasite.Game;

public interface IStructuredFileProvider
{
    Task<StructuredFile> GetAsync(string path);
}
