using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RikiPath.Application.IServices;
using RikiPath.Application.Requests.PracticeExercises;
using RikiPath.Domain.Enums;

namespace RikiPath.WebApi.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = "Learner")]
    public class PracticeExerciseController(
    IPracticeExerciseService practiceExerciseService,
    IClaimService claimService) : ControllerBase
    {
        [HttpGet("lesson/{lessonId:int}")]
        [RequireFeature(FeatureCodes.PracticeExercises)]
        public async Task<IActionResult> GetByLesson(int lessonId, CancellationToken cancellationToken)
        {
            var userId = claimService.GetUserClaim().Id;
            var result = await practiceExerciseService.GetByLessonAsync(lessonId, userId, cancellationToken);
            return StatusCode((int)result.StatusCode, result);
        }

        [HttpGet("skill")]
        [RequireFeature(FeatureCodes.PracticeExercises)]
        public async Task<IActionResult> GetByLanguageSkill(
            [FromQuery] int languageSkillId,
            [FromQuery] int certificateLevelId,
            CancellationToken cancellationToken)
        {
            var userId = claimService.GetUserClaim().Id;
            var result = await practiceExerciseService.GetByLanguageSkillAsync(
                languageSkillId,
                certificateLevelId,
                userId,
                cancellationToken);
            return StatusCode((int)result.StatusCode, result);
        }

        [HttpGet("self-practice")]
        public async Task<IActionResult> GetSelfPracticeCatalog(
            [FromQuery] int? certificateLevelId,
            CancellationToken cancellationToken)
        {
            var userId = claimService.GetUserClaim().Id;
            var result = await practiceExerciseService.GetSelfPracticeCatalogAsync(
                certificateLevelId,
                userId,
                cancellationToken);
            return StatusCode((int)result.StatusCode, result);
        }

        [HttpPost("{practiceExerciseId:int}/start")]
        [RequireFeature(FeatureCodes.PracticeExercises)]
        public async Task<IActionResult> StartAttempt(int practiceExerciseId, CancellationToken cancellationToken)
        {
            var userId = claimService.GetUserClaim().Id;
            var result = await practiceExerciseService.StartAttemptAsync(practiceExerciseId, userId, cancellationToken);
            return StatusCode((int)result.StatusCode, result);
        }

        [HttpPost("attempt/{attemptId:int}/submit")]
        [RequireFeature(FeatureCodes.PracticeExercises)]
        public async Task<IActionResult> SubmitAttempt(
            int attemptId,
            [FromBody] SubmitPracticeAttemptRequest request,
            CancellationToken cancellationToken)
        {
            var userId = claimService.GetUserClaim().Id;
            var result = await practiceExerciseService.SubmitAttemptAsync(attemptId, userId, request, cancellationToken);
            return StatusCode((int)result.StatusCode, result);
        }

        [HttpGet("attempt/{attemptId:int}")]
        public async Task<IActionResult> GetAttemptResult(int attemptId, CancellationToken cancellationToken)
        {
            var userId = claimService.GetUserClaim().Id;
            var result = await practiceExerciseService.GetAttemptResultAsync(attemptId, userId, cancellationToken);
            return StatusCode((int)result.StatusCode, result);
        }
    }
}
