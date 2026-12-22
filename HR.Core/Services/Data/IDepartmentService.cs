using HR.Data.Entities;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace HR.Services.Data
{
    public interface IDepartmentService
    {
        Task<List<Department>> GetAllAsync(bool onlyActive = false);
        Task<Department?> GetByIdAsync(short id);
        Task<List<Department>> GetTreeAsync();
        Task<bool> ExistsTitleAsync(string title, short? parentId = null, short? excludeId = null);

        Task<Department> CreateAsync(Department department);
        Task<Department> UpdateAsync(Department department);
        Task<Department> ReparentAsync(short id, short? newParentId);
        Task<List<Department>> GetEligibleParentsAsync(short? editingId = null);
        Task<bool> DeleteAsync(short id);
        Task<Dictionary<short, int>> CountMembersAsync();
    }
}
