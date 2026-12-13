using System.Collections.Generic;

namespace RikiPath.Domain.Entities
{
    /// <summary>
    /// Admin-configurable structure for Placement and CourseFinal competency assessments
    /// and the post-assessment skill chart. A null CertificateLevelId represents the global default.
    /// </summary>
    public class PlacementAssessmentConfig : Base
    {
        public int Id { get; set; }
        public int? CertificateLevelId { get; set; }
        public CertificateLevel? CertificateLevel { get; set; }
        public int TimeLimitMinutes { get; set; } = 30;
        public int MinSkillsForRadarChart { get; set; } = 3;
        public bool IsActive { get; set; } = true;

        public List<PlacementAssessmentSkillConfig> Skills { get; set; } = [];
    }
}
