using UnityEngine;

namespace Vengadores.Utility.LogWrapper
{
    /// <summary>
    /// 原框架依赖 Vengadores.Utility.LogWrapper.GameLog（未随包提供）。
    /// 这里做一层最薄的转发，保留原调用签名，方便以后换成你自己的日志系统。
    /// 换成真实实现时，直接删掉这个文件、把同名类放进工程即可，框架调用点一处都不用改。
    /// </summary>
    public static class GameLog
    {
        /// <summary>关掉后只保留 Error（Warning 静音）。</summary>
        public static bool LogWarnings = true;

        public static void Log(string tag, string message, Object context = null)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log(Format(tag, message), context);
#endif
        }

        public static void LogWarning(string tag, string message, Object context = null)
        {
            if (!LogWarnings) return;
            Debug.LogWarning(Format(tag, message), context);
        }

        public static void LogError(string tag, string message, Object context = null)
        {
            Debug.LogError(Format(tag, message), context);
        }

        private static string Format(string tag, string message)
        {
            return string.IsNullOrEmpty(tag) ? message : "[" + tag + "] " + message;
        }
    }
}
