using MedicBot.Model;

namespace MedicBot.Manager;

public interface IProfileManager
{
    Task<ProfileDto> GetAsync(ulong userId);
}
