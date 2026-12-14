using System;
using System.Threading;
using System.Threading.Tasks;
using SplatterVault.Voice.Http;
using UnityEngine.Networking;

namespace SplatterVault.Voice.Unity
{
    /// <summary>
    /// IVoiceHttp over UnityWebRequest. Main thread only (UnityWebRequest is not thread-safe).
    /// Timeout per request; cancellation aborts the request on the main thread.
    /// </summary>
    internal sealed class UnityWebRequestVoiceHttp : IVoiceHttp
    {
        public Task<VoiceHttpResponse> SendAsync(VoiceHttpRequest request, CancellationToken ct)
        {
            var tcs = new TaskCompletionSource<VoiceHttpResponse>();
            if (ct.IsCancellationRequested)
            {
                tcs.SetCanceled();
                return tcs.Task;
            }

            var uwr = new UnityWebRequest(request.Url, request.Method);
            if (request.Body != null && request.Body.Length > 0)
            {
                uwr.uploadHandler = new UploadHandlerRaw(request.Body);
            }
            uwr.downloadHandler = new DownloadHandlerBuffer();
            uwr.timeout = request.TimeoutSeconds;
            uwr.redirectLimit = 0; // a voice-key request must never be replayed to another host
            foreach (var h in request.Headers)
                uwr.SetRequestHeader(h.Key, h.Value);

            CancellationTokenRegistration reg = default;
            int done = 0;

            void Finish()
            {
                if (Interlocked.Exchange(ref done, 1) != 0) return;
                reg.Dispose();
                var res = new VoiceHttpResponse();
                try
                {
                    res.Status = (int)uwr.responseCode;
                    res.Body = uwr.downloadHandler != null ? uwr.downloadHandler.text : null;
                    res.DateHeader = uwr.GetResponseHeader("Date");
                    bool transportFailed = uwr.result == UnityWebRequest.Result.ConnectionError ||
                                           uwr.result == UnityWebRequest.Result.DataProcessingError;
                    if (transportFailed || res.Status == 0)
                    {
                        res.Status = 0;
                        res.TransportError = uwr.error;
                        res.TimedOut = uwr.error != null &&
                                       uwr.error.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0;
                    }
                }
                finally
                {
                    uwr.Dispose();
                }
                if (ct.IsCancellationRequested) tcs.TrySetCanceled();
                else tcs.TrySetResult(res);
            }

            UnityWebRequestAsyncOperation op;
            try
            {
                op = uwr.SendWebRequest();
            }
            catch (Exception e)
            {
                uwr.Dispose();
                tcs.SetResult(new VoiceHttpResponse { Status = 0, TransportError = e.Message });
                return tcs.Task;
            }

            if (ct.CanBeCanceled)
            {
                // Abort must run on the main thread; the token may fire elsewhere.
                reg = ct.Register(() => MainThread.Post(() =>
                {
                    if (Volatile.Read(ref done) == 0)
                    {
                        try { uwr.Abort(); } catch (Exception) { /* already finished */ }
                    }
                }));
            }

            if (op.isDone) Finish();
            else op.completed += _ => Finish();
            return tcs.Task;
        }
    }
}
