using Pallasite.API.Game.Types.Players;

namespace Pallasite.API;

public interface IJobManager
{
    Job? Get(EPlayerClassGendered playerClass);
}
