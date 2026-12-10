/**
 * This file is part of AriaNet by huming2207, licensed under the CC-BY-NC-SA 3.0 Australian Licence.
 * You can find the original code in this GitHub repository: https://github.com/huming2207/AriaNet
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;
using AriaNet.Attributes;
using XIVLauncher.Common.Game.Patch.Acquisition.Aria.JsonRpc;
using XIVLauncher.Common.Serialization;

namespace AriaNet
{
    public class AriaManager
    {
        private readonly JsonRpcHttpClient rpcClient;
        private readonly string secret;
        
        public AriaManager(string secret, string rpcUrl = "http://localhost:6800/jsonrpc")
        {
            this.secret = secret;
            this.rpcClient = new JsonRpcHttpClient(rpcUrl);
        }

        private async Task<T> Invoke<T>(string method, JsonTypeInfo<JsonRpcResponse<T>> responseTypeInfo, params object[] arguments)
        {
            var args = new object[arguments.Length + 1];
            args[0] = $"token:{this.secret}";
            Array.Copy(arguments, 0, args, 1, arguments.Length);

            return await this.rpcClient.Invoke(method, responseTypeInfo, args);
        }

        public async Task<string> AddUri(List<string> uriList)
        {
            return await Invoke("aria2.addUri", CommonJsonContext.Default.JsonRpcResponseString, uriList);
        }

        public async Task<string> AddUri(List<string> uriList, string userAgent, string referrer)
        {
            return await Invoke("aria2.addUri", CommonJsonContext.Default.JsonRpcResponseString, uriList,
                new Dictionary<string, string>
                {
                    {"user-agent", userAgent},
                    {"referer", referrer}
                });
        }

        public async Task<string> AddUri(List<string> uriList, Dictionary<string, string> options)
        {
            return await Invoke("aria2.addUri", CommonJsonContext.Default.JsonRpcResponseString, uriList, options);
        }

        public async Task<string> AddMetaLink(string filePath)
        {
            var metaLinkBase64 = Convert.ToBase64String(File.ReadAllBytes(filePath));
            return await Invoke("aria2.addMetalink", CommonJsonContext.Default.JsonRpcResponseString, metaLinkBase64);
        }
        
        public async Task<string> AddTorrent(string filePath)
        {
            var torrentBase64 = Convert.ToBase64String(File.ReadAllBytes(filePath));
            return await Invoke("aria2.addTorrent", CommonJsonContext.Default.JsonRpcResponseString, torrentBase64);
        }

        public async Task<string> RemoveTask(string gid, bool forceRemove = false)
        {
            if (!forceRemove)
            {
                return await Invoke("aria2.remove", CommonJsonContext.Default.JsonRpcResponseString, gid);
            }
            else
            {
                return await Invoke("aria2.forceRemove", CommonJsonContext.Default.JsonRpcResponseString, gid);
            }
        }

        public async Task<string> PauseTask(string gid, bool forcePause = false)
        {
            if (!forcePause)
            {
                return await Invoke("aria2.pause", CommonJsonContext.Default.JsonRpcResponseString, gid);
            }
            else
            {
                return await Invoke("aria2.forcePause", CommonJsonContext.Default.JsonRpcResponseString, gid);
            }
        }

        public async Task<bool> PauseAllTasks()
        {
            return (await Invoke("aria2.pauseAll", CommonJsonContext.Default.JsonRpcResponseString)).Contains("OK");
        }
        
        public async Task<bool> UnpauseAllTasks()
        {
            return (await Invoke("aria2.unpauseAll", CommonJsonContext.Default.JsonRpcResponseString)).Contains("OK");
        }

        public async Task<string> UnpauseTask(string gid)
        {
            return await Invoke("aria2.unpause", CommonJsonContext.Default.JsonRpcResponseString, gid);
        }

        public async Task<AriaStatus> GetStatus(string gid)
        {
            return await Invoke("aria2.tellStatus", CommonJsonContext.Default.JsonRpcResponseAriaStatus, gid);
        }

        public async Task<AriaUri> GetUris(string gid)
        {
            return await Invoke("aria2.getUris", CommonJsonContext.Default.JsonRpcResponseAriaUri, gid);
        }

        public async Task<AriaFile> GetFiles(string gid)
        {
            return await Invoke("aria2.getFiles", CommonJsonContext.Default.JsonRpcResponseAriaFile, gid);
        }

        public async Task<AriaTorrent> GetPeers(string gid)
        {
            return await Invoke("aria2.getPeers", CommonJsonContext.Default.JsonRpcResponseAriaTorrent, gid);
        }

        public async Task<AriaServer> GetServers(string gid)
        {
            return await Invoke("aria2.getServers", CommonJsonContext.Default.JsonRpcResponseAriaServer, gid);
        }
        
        public async Task<AriaStatus> GetActiveStatus(string gid)
        {
            return await Invoke("aria2.tellActive", CommonJsonContext.Default.JsonRpcResponseAriaStatus, gid);
        }
        public async Task<AriaOption> GetOption(string gid)
        {
            return await Invoke("aria2.getOption", CommonJsonContext.Default.JsonRpcResponseAriaOption, gid);
        }


        public async Task<bool> ChangeOption(string gid, AriaOption option)
        {
            return (await Invoke("aria2.changeOption", CommonJsonContext.Default.JsonRpcResponseString, gid, option))
                .Contains("OK");
        }
        
        public async Task<AriaOption> GetGlobalOption()
        {
            return await Invoke("aria2.getGlobalOption", CommonJsonContext.Default.JsonRpcResponseAriaOption);
        }
        
        public async Task<bool> ChangeGlobalOption(AriaOption option)
        {
            return (await Invoke("aria2.changeGlobalOption", CommonJsonContext.Default.JsonRpcResponseString, option))
                .Contains("OK");
        }

        public async Task<AriaGlobalStatus> GetGlobalStatus()
        {
            return await Invoke("aria2.getGlobalStat", CommonJsonContext.Default.JsonRpcResponseAriaGlobalStatus);
        }

        public async Task<bool> PurgeDownloadResult()
        {
            return (await Invoke("aria2.purgeDownloadResult", CommonJsonContext.Default.JsonRpcResponseString)).Contains("OK");
        }
        
        public async Task<bool> RemoveDownloadResult(string gid)
        {
            return (await Invoke("aria2.removeDownloadResult", CommonJsonContext.Default.JsonRpcResponseString, gid))
                .Contains("OK");
        }

        public async Task<AriaVersionInfo> GetVersion()
        {
            return await Invoke("aria2.getVersion", CommonJsonContext.Default.JsonRpcResponseAriaVersionInfo);
        }
        
        public async Task<AriaSession> GetSessionInfo()
        {
            return await Invoke("aria2.getSessionInfo", CommonJsonContext.Default.JsonRpcResponseAriaSession);
        }

        public async Task<bool> Shutdown(bool forceShutdown = false)
        {
            if (!forceShutdown)
            {
                return (await Invoke("aria2.shutdown", CommonJsonContext.Default.JsonRpcResponseString)).Contains("OK");
            }
            else
            {
                return (await Invoke("aria2.forceShutdown", CommonJsonContext.Default.JsonRpcResponseString)).Contains("OK");
            }
        }

        public async Task<bool> SaveSession()
        {
            return (await Invoke("aria2.saveSession", CommonJsonContext.Default.JsonRpcResponseString)).Contains("OK");
        }
    }
}