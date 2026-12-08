using TxSemanticLab.Core;

namespace TxSemanticLab.App.Base;

public static class StartupInfo
{
    public static string Title => ApplicationIdentity.Name;

    public static string Message =>
        "12단계: 연구 결과 · 실행 절차 · 시연 안내\n\n실제 답변 품질 개선과 사내 RDF 승인은 미완료입니다.";
}
