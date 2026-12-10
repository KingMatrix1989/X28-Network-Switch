public static class ApiTests {
    class Mock : System.Net.Http.HttpMessageHandler {
        public string Fail = "";
        public System.Collections.Generic.List<string> Commands = new System.Collections.Generic.List<string>();
        protected override async System.Threading.Tasks.Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage req, System.Threading.CancellationToken ct) {
            var js=new System.Web.Script.Serialization.JavaScriptSerializer();
            var d=js.Deserialize<System.Collections.Generic.Dictionary<string,object>>(await req.Content.ReadAsStringAsync());
            int cmd=System.Convert.ToInt32(d["cmd"]);
            var result=new System.Collections.Generic.Dictionary<string,object>{{"success",true},{"cmd",cmd}};
            if(cmd==232) {result["token"]="test-nonce";result["buffer"]="0";result["netx_login_time"]=Fail=="locked"?30:949;}
            else if(cmd==100) {
                Assert(d.ContainsKey("isAutoUpgrade") && (string)d["isAutoUpgrade"]=="0" && System.Convert.ToInt32(d["subcmd"])==0,"complete firmware login schema");
                using(var sha=System.Security.Cryptography.SHA256.Create()) {
                    var expected=System.BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes("test-nonce"+"test-password"))).Replace("-","").ToLowerInvariant();
                    Assert((string)d["passwd"]==expected,"challenge hash");
                }
                if(Fail=="login") result["login_fail"]="fail"; else result["sessionId"]="test-session";
            } else if(cmd==233) {
                Assert((string)d["sessionId"]=="test-session","session propagated"); result["token"]="test-token";
            } else if(cmd==270) {
                Assert((string)d["token"]=="test-token","fresh AT token");
                var command=System.Text.Encoding.ASCII.GetString(System.Convert.FromBase64String((string)d["atInfo"])); Commands.Add(command);
                if(Fail=="lost") throw new System.Net.Http.HttpRequestException("Connection lost");
                result["flag"]=command=="AT+COPS?" ? "+COPS: 1,2,'43211',13\r\nOK\r\n" : "\r\nOK\r\n";
                if(Fail=="at") result["flag"]="\r\n+CME ERROR: 30\r\n";
                if(Fail=="expired") {result["success"]=false;result["message"]="LOGIN_TIMEOUT";}
                if(Fail=="malformed") return new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new System.Net.Http.StringContent("<html>login</html>")};
            } else throw new System.Exception("Unexpected command");
            return new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new System.Net.Http.StringContent(js.Serialize(result))};
        }
    }
    static void Assert(bool ok,string name) {if(!ok)throw new System.Exception("FAILED: "+name);}
    static async System.Threading.Tasks.Task ExpectedError(System.Func<System.Threading.Tasks.Task> f) {try {await f();}catch(X28Switch.RouterException){return;}throw new System.Exception("Expected failure");}
    public static async System.Threading.Tasks.Task<string> Run() {
        var cases=new []{"+COPS: 1,2,'43211',13\r\nOK","+COPS: 1,2,\"43211\",7\r\nOK","+COPS: 1,0,\"MCI\",7\r\nOK"};
        foreach(var raw in cases) Assert(X28Switch.OperatorState.Parse(raw).Matches("43211"),"MCI parsing");
        foreach(var raw in new []{"+COPS: 1,2,'43220',7", "+COPS: 1,0,\"RighTel\",7"}) {
            var rightel=X28Switch.OperatorState.Parse(raw);
            Assert(rightel.Name=="Rightel" && rightel.Matches("43220"),"Rightel numeric/name parsing");
            Assert(!rightel.Matches("43211") && !rightel.Matches("43235"),"Rightel distinct from other carriers");
        }
        Assert(!X28Switch.OperatorState.Parse("+COPS: 0,2,'43220',7").Matches("43220"),"automatic Rightel is not manual");
        Assert(X28Switch.OperatorState.Parse("+COPS: 0,2,\"43235\",7").Matches("auto"),"auto parsing");
        Assert(!X28Switch.OperatorState.Parse("+COPS: 0").Matches("auto"),"unregistered auto not success");
        Assert(!X28Switch.OperatorState.Parse("+COPS: 4,2,'43211',13").Matches("43211"),"fallback mode not manual");
        foreach(var invalid in new []{"http://example.com","http://8.8.8.8","http://user:pass@192.168.70.1","http://192.168.70.1/evil","http://192.168.70.1?x=1","http://127.0.0.1"}) {
            bool blocked=false;try{X28Switch.RouterClient.ValidateAddress(invalid);}catch(X28Switch.RouterException){blocked=true;}Assert(blocked,"invalid endpoint blocked");
        }
        var mock=new Mock(); using(var client=new X28Switch.RouterClient("http://192.168.70.1",mock)) {
            await client.Login("admin","test-password"); var state=await client.ReadState(); Assert(state.Matches("43211"),"read-only workflow"); Assert(mock.Commands.Count==1 && mock.Commands[0]=="AT+COPS?","no mutation at login");
            await client.Select("43211");await client.Select("43235");await client.Select("43220");await client.Select("auto");
            Assert(mock.Commands[1]=="AT+COPS=1,2,\"43211\"" && mock.Commands[2]=="AT+COPS=1,2,\"43235\"" && mock.Commands[3]=="AT+COPS=1,2,\"43220\"" && mock.Commands[4]=="AT+COPS=0","four exact commands");
            mock.Fail="at";await ExpectedError(async delegate{await client.ReadState();});
            await ExpectedError(async delegate{await client.Select("43220");});
            mock.Fail="lost";int before=mock.Commands.Count;await ExpectedError(async delegate{await client.Select("43235");});Assert(mock.Commands.Count==before+1,"uncertain mutation not replayed");
            mock.Fail="malformed";await ExpectedError(async delegate{await client.ReadState();});
            mock.Fail="expired";await ExpectedError(async delegate{await client.ReadState();});Assert(!client.Authenticated,"expired session disabled");
        }
        mock=new Mock{Fail="login"};using(var client=new X28Switch.RouterClient("http://192.168.70.1",mock)) {await ExpectedError(async delegate{await client.Login("admin","test-password");});Assert(!client.Authenticated,"failed login disabled");Assert(mock.Commands.Count==0,"no AT after failed login");}
        mock=new Mock{Fail="locked"};using(var client=new X28Switch.RouterClient("http://192.168.70.1",mock)) {await ExpectedError(async delegate{await client.Login("admin","test-password");});Assert(!client.Authenticated,"active lockout respected");}
        return "PASS: parsing including Rightel; private-address validation; challenge authentication; token/session propagation; read-only connection; all four command payloads; Rightel rejection; AT error; invalid JSON; session expiry; failed login; elapsed lockout interpretation.";
    }
}
