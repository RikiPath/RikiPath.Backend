namespace RikiPath.Domain.Enums
{
    public enum AttemptKind
    {
        MockTest = 0,
        Placement = 1,
        /// <summary>
        /// Competency assessment bound to one class enrollment (same engine and scale as Placement).
        /// The snapshot Purpose tells it apart: "CourseBaseline" (pre-course result pinned to the class)
        /// or "CourseFinal" (end-of-course assessment). Never part of the learner's global Placement history.
        /// </summary>
        CourseAssessment = 2
    }
}
