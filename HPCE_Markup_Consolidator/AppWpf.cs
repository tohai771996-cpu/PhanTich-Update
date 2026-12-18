using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Forms;
using Application = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;
using TextBox = System.Windows.Controls.TextBox;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ProgressBar = System.Windows.Controls.ProgressBar;

namespace HPCEMarkupConsolidator {
    public class Program : Application {
        private Window _mainWindow;
        private TextBox _txtFolder;
        private TextBox _txtExclude;
        private TextBox _txtProject;
        private TextBox _txtOutputName;
        private CheckBox _chkPdf;
        private CheckBox _chkMsg;
        private CheckBox _chkTxt;
        private ProgressBar _progressBar;
        private TextBox _txtLog;
        private Button _btnRun;
        private Button _btnOpenFile;
        private Button _btnOpenFolder;

        private string _lastGeneratedFile = "";
        private string _lastFolder = "";

        private static readonly string EMBEDDED_XAML_B64 = "PFdpbmRvdyB4bWxucz0iaHR0cDovL3NjaGVtYXMubWljcm9zb2Z0LmNvbS93aW5meC8yMDA2L3hhbWwvcHJlc2VudGF0aW9uIgogICAgICAgIHhtbG5zOng9Imh0dHA6Ly9zY2hlbWFzLm1pY3Jvc29mdC5jb20vd2luZngvMjAwNi94YW1sIgogICAgICAgIFRpdGxlPSJIUENFIC0gUmV2aWV3IE1hcmt1cHMgQ29uc29saWRhdG9yIChXUEYgQXBwKSIKICAgICAgICBXaWR0aD0iODgwIiBIZWlnaHQ9IjcwMCIgTWluV2lkdGg9IjgyMCIgTWluSGVpZ2h0PSI2MjAiCiAgICAgICAgV2luZG93U3RhcnR1cExvY2F0aW9uPSJDZW50ZXJTY3JlZW4iCiAgICAgICAgQmFja2dyb3VuZD0iI0Y4RkFGQyIgRm9udEZhbWlseT0iU2Vnb2UgVUkiPgogICAgPFdpbmRvdy5SZXNvdXJjZXM+CiAgICAgICAgPFN0eWxlIFRhcmdldFR5cGU9IkJ1dHRvbiIgeDpLZXk9IlByaW1hcnlCdG4iPgogICAgICAgICAgICA8U2V0dGVyIFByb3BlcnR5PSJCYWNrZ3JvdW5kIiBWYWx1ZT0iIzI1NjNFQiIvPgogICAgICAgICAgICA8U2V0dGVyIFByb3BlcnR5PSJGb3JlZ3JvdW5kIiBWYWx1ZT0iV2hpdGUiLz4KICAgICAgICAgICAgPFNldHRlciBQcm9wZXJ0eT0iRm9udFdlaWdodCIgVmFsdWU9IkJvbGQiLz4KICAgICAgICAgICAgPFNldHRlciBQcm9wZXJ0eT0iRm9udFNpemUiIFZhbHVlPSIxMyIvPgogICAgICAgICAgICA8U2V0dGVyIFByb3BlcnR5PSJQYWRkaW5nIiBWYWx1ZT0iMTYsOCIvPgogICAgICAgICAgICA8U2V0dGVyIFByb3BlcnR5PSJCb3JkZXJUaGlja25lc3MiIFZhbHVlPSIwIi8+CiAgICAgICAgICAgIDxTZXR0ZXIgUHJvcGVydHk9IkN1cnNvciIgVmFsdWU9IkhhbmQiLz4KICAgICAgICAgICAgPFNldHRlciBQcm9wZXJ0eT0iVGVtcGxhdGUiPgogICAgICAgICAgICAgICAgPFNldHRlci5WYWx1ZT4KICAgICAgICAgICAgICAgICAgICA8Q29udHJvbFRlbXBsYXRlIFRhcmdldFR5cGU9IkJ1dHRvbiI+CiAgICAgICAgICAgICAgICAgICAgICAgIDxCb3JkZXIgQmFja2dyb3VuZD0ie1RlbXBsYXRlQmluZGluZyBCYWNrZ3JvdW5kfSIgQ29ybmVyUmFkaXVzPSI2IiBQYWRkaW5nPSJ7VGVtcGxhdGVCaW5kaW5nIFBhZGRpbmd9Ij4KICAgICAgICAgICAgICAgICAgICAgICAgICAgIDxDb250ZW50UHJlc2VudGVyIEhvcml6b250YWxBbGlnbm1lbnQ9IkNlbnRlciIgVmVydGljYWxBbGlnbm1lbnQ9IkNlbnRlciIvPgogICAgICAgICAgICAgICAgICAgICAgICA8L0JvcmRlcj4KICAgICAgICAgICAgICAgICAgICA8L0NvbnRyb2xUZW1wbGF0ZT4KICAgICAgICAgICAgICAgIDwvU2V0dGVyLlZhbHVlPgogICAgICAgICAgICA8L1NldHRlcj4KICAgICAgICA8L1N0eWxlPgoKICAgICAgICA8U3R5bGUgVGFyZ2V0VHlwZT0iQnV0dG9uIiB4OktleT0iU2Vjb25kYXJ5QnRuIj4KICAgICAgICAgICAgPFNldHRlciBQcm9wZXJ0eT0iQmFja2dyb3VuZCIgVmFsdWU9IiNFMkU4RjAiLz4KICAgICAgICAgICAgPFNldHRlciBQcm9wZXJ0eT0iRm9yZWdyb3VuZCIgVmFsdWU9IiMxRTI5M0IiLz4KICAgICAgICAgICAgPFNldHRlciBQcm9wZXJ0eT0iRm9udFdlaWdodCIgVmFsdWU9IlNlbWlCb2xkIi8+CiAgICAgICAgICAgIDxTZXR0ZXIgUHJvcGVydHk9IkZvbnRTaXplIiBWYWx1ZT0iMTIiLz4KICAgICAgICAgICAgPFNldHRlciBQcm9wZXJ0eT0iUGFkZGluZyIgVmFsdWU9IjEyLDYiLz4KICAgICAgICAgICAgPFNldHRlciBQcm9wZXJ0eT0iQm9yZGVyVGhpY2tuZXNzIiBWYWx1ZT0iMCIvPgogICAgICAgICAgICA8U2V0dGVyIFByb3BlcnR5PSJDdXJzb3IiIFZhbHVlPSJIYW5kIi8+CiAgICAgICAgICAgIDxTZXR0ZXIgUHJvcGVydHk9IlRlbXBsYXRlIj4KICAgICAgICAgICAgICAgIDxTZXR0ZXIuVmFsdWU+CiAgICAgICAgICAgICAgICAgICAgPENvbnRyb2xUZW1wbGF0ZSBUYXJnZXRUeXBlPSJCdXR0b24iPgogICAgICAgICAgICAgICAgICAgICAgICA8Qm9yZGVyIEJhY2tncm91bmQ9IntUZW1wbGF0ZUJpbmRpbmcgQmFja2dyb3VuZH0iIENvcm5lclJhZGl1cz0iNSIgUGFkZGluZz0ie1RlbXBsYXRlQmluZGluZyBQYWRkaW5nfSI+CiAgICAgICAgICAgICAgICAgICAgICAgICAgICA8Q29udGVudFByZXNlbnRlciBIb3Jpem9udGFsQWxpZ25tZW50PSJDZW50ZXIiIFZlcnRpY2FsQWxpZ25tZW50PSJDZW50ZXIiLz4KICAgICAgICAgICAgICAgICAgICAgICAgPC9Cb3JkZXI+CiAgICAgICAgICAgICAgICAgICAgPC9Db250cm9sVGVtcGxhdGU+CiAgICAgICAgICAgICAgICA8L1NldHRlci5WYWx1ZT4KICAgICAgICAgICAgPC9TZXR0ZXI+CiAgICAgICAgPC9TdHlsZT4KCiAgICAgICAgPFN0eWxlIFRhcmdldFR5cGU9IkJ1dHRvbiIgeDpLZXk9IlRlYWxCdG4iPgogICAgICAgICAgICA8U2V0dGVyIFByb3BlcnR5PSJCYWNrZ3JvdW5kIiBWYWx1ZT0iIzBGNzY2RSIvPgogICAgICAgICAgICA8U2V0dGVyIFByb3BlcnR5PSJGb3JlZ3JvdW5kIiBWYWx1ZT0iV2hpdGUiLz4KICAgICAgICAgICAgPFNldHRlciBQcm9wZXJ0eT0iRm9udFdlaWdodCIgVmFsdWU9IkJvbGQiLz4KICAgICAgICAgICAgPFNldHRlciBQcm9wZXJ0eT0iRm9udFNpemUiIFZhbHVlPSIxMiIvPgogICAgICAgICAgICA8U2V0dGVyIFByb3BlcnR5PSJQYWRkaW5nIiBWYWx1ZT0iMTQsOCIvPgogICAgICAgICAgICA8U2V0dGVyIFByb3BlcnR5PSJCb3JkZXJUaGlja25lc3MiIFZhbHVlPSIwIi8+CiAgICAgICAgICAgIDxTZXR0ZXIgUHJvcGVydHk9IkN1cnNvciIgVmFsdWU9IkhhbmQiLz4KICAgICAgICAgICAgPFNldHRlciBQcm9wZXJ0eT0iVGVtcGxhdGUiPgogICAgICAgICAgICAgICAgPFNldHRlci5WYWx1ZT4KICAgICAgICAgICAgICAgICAgICA8Q29udHJvbFRlbXBsYXRlIFRhcmdldFR5cGU9IkJ1dHRvbiI+CiAgICAgICAgICAgICAgICAgICAgICAgIDxCb3JkZXIgQmFja2dyb3VuZD0ie1RlbXBsYXRlQmluZGluZyBCYWNrZ3JvdW5kfSIgQ29ybmVyUmFkaXVzPSI2IiBQYWRkaW5nPSJ7VGVtcGxhdGVCaW5kaW5nIFBhZGRpbmd9Ij4KICAgICAgICAgICAgICAgICAgICAgICAgICAgIDxDb250ZW50UHJlc2VudGVyIEhvcml6b250YWxBbGlnbm1lbnQ9IkNlbnRlciIgVmVydGljYWxBbGlnbm1lbnQ9IkNlbnRlciIvPgogICAgICAgICAgICAgICAgICAgICAgICA8L0JvcmRlcj4KICAgICAgICAgICAgICAgICAgICA8L0NvbnRyb2xUZW1wbGF0ZT4KICAgICAgICAgICAgICAgIDwvU2V0dGVyLlZhbHVlPgogICAgICAgICAgICA8L1NldHRlcj4KICAgICAgICA8L1N0eWxlPgogICAgPC9XaW5kb3cuUmVzb3VyY2VzPgoKICAgIDxHcmlkPgogICAgICAgIDxHcmlkLlJvd0RlZmluaXRpb25zPgogICAgICAgICAgICA8Um93RGVmaW5pdGlvbiBIZWlnaHQ9Ijc1Ii8+CiAgICAgICAgICAgIDxSb3dEZWZpbml0aW9uIEhlaWdodD0iKiIvPgogICAgICAgIDwvR3JpZC5Sb3dEZWZpbml0aW9ucz4KCiAgICAgICAgPCEtLSBIRUFERVIgLS0+CiAgICAgICAgPEJvcmRlciBHcmlkLlJvdz0iMCIgQmFja2dyb3VuZD0iIzBGMTcyQSIgUGFkZGluZz0iMjIsMTIiPgogICAgICAgICAgICA8U3RhY2tQYW5lbCBWZXJ0aWNhbEFsaWdubWVudD0iQ2VudGVyIj4KICAgICAgICAgICAgICAgIDxUZXh0QmxvY2sgVGV4dD0i8J+Pl++4jyAgSFBDRSBQVFkgTFREIC0gUkVWSUVXIE1BUktVUFMgQ09OU09MSURBVE9SIiAKICAgICAgICAgICAgICAgICAgICAgICAgICAgRm9udFNpemU9IjE2IiBGb250V2VpZ2h0PSJCb2xkIiBGb3JlZ3JvdW5kPSJXaGl0ZSIvPgogICAgICAgICAgICAgICAgPFRleHRCbG9jayBUZXh0PSJC4buZIGPDtG5nIGPhu6UgdOG7sSDEkeG7mW5nIGjDs2EgdOG7lW5nIGjhu6NwIHJldmlldyBtYXJrdXBzIMSRYSBu4buBbiB04bqjbmcgKFBERiwgRW1haWwsIFRleHQpIOKelCBCw6FvIGPDoW8gRXhjZWwgNSBTaGVldCIgCiAgICAgICAgICAgICAgICAgICAgICAgICAgIEZvbnRTaXplPSIxMSIgRm9yZWdyb3VuZD0iIzk0QTNCOCIgTWFyZ2luPSIwLDMsMCwwIi8+CiAgICAgICAgICAgIDwvU3RhY2tQYW5lbD4KICAgICAgICA8L0JvcmRlcj4KCiAgICAgICAgPCEtLSBNQUlOIENPTlRFTlQgLS0+CiAgICAgICAgPEdyaWQgR3JpZC5Sb3c9IjEiIE1hcmdpbj0iMjAsMTUsMjAsMTUiPgogICAgICAgICAgICA8R3JpZC5Sb3dEZWZpbml0aW9ucz4KICAgICAgICAgICAgICAgIDxSb3dEZWZpbml0aW9uIEhlaWdodD0iQXV0byIvPgogICAgICAgICAgICAgICAgPFJvd0RlZmluaXRpb24gSGVpZ2h0PSJBdXRvIi8+CiAgICAgICAgICAgICAgICA8Um93RGVmaW5pdGlvbiBIZWlnaHQ9IioiLz4KICAgICAgICAgICAgICAgIDxSb3dEZWZpbml0aW9uIEhlaWdodD0iQXV0byIvPgogICAgICAgICAgICA8L0dyaWQuUm93RGVmaW5pdGlvbnM+CgogICAgICAgICAgICA8IS0tIENBUkQgMTogRk9MREVSIC0tPgogICAgICAgICAgICA8Qm9yZGVyIEdyaWQuUm93PSIwIiBCYWNrZ3JvdW5kPSJXaGl0ZSIgQm9yZGVyQnJ1c2g9IiNFMkU4RjAiIEJvcmRlclRoaWNrbmVzcz0iMSIgQ29ybmVyUmFkaXVzPSI4IiBQYWRkaW5nPSIxNCwxMCIgTWFyZ2luPSIwLDAsMCwxMCI+CiAgICAgICAgICAgICAgICA8U3RhY2tQYW5lbD4KICAgICAgICAgICAgICAgICAgICA8VGV4dEJsb2NrIFRleHQ9IvCfk4IgIFRoxrAgTeG7pWMgQ2jhu6lhIEjhu5MgU8ahIFJldmlldyIgRm9udFdlaWdodD0iQm9sZCIgRm9yZWdyb3VuZD0iIzBGMTcyQSIgRm9udFNpemU9IjEyIiBNYXJnaW49IjAsMCwwLDgiLz4KICAgICAgICAgICAgICAgICAgICA8R3JpZD4KICAgICAgICAgICAgICAgICAgICAgICAgPEdyaWQuQ29sdW1uRGVmaW5pdGlvbnM+CiAgICAgICAgICAgICAgICAgICAgICAgICAgICA8Q29sdW1uRGVmaW5pdGlvbiBXaWR0aD0iKiIvPgogICAgICAgICAgICAgICAgICAgICAgICAgICAgPENvbHVtbkRlZmluaXRpb24gV2lkdGg9IjEzMCIvPgogICAgICAgICAgICAgICAgICAgICAgICA8L0dyaWQuQ29sdW1uRGVmaW5pdGlvbnM+CiAgICAgICAgICAgICAgICAgICAgICAgIDxUZXh0Qm94IHg6TmFtZT0idHh0Rm9sZGVyIiBHcmlkLkNvbHVtbj0iMCIgSGVpZ2h0PSIzMiIgVmVydGljYWxDb250ZW50QWxpZ25tZW50PSJDZW50ZXIiIAogICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICBQYWRkaW5nPSI4LDAiIEZvbnRTaXplPSIxMiIgQm9yZGVyQnJ1c2g9IiNDQkQ1RTEiIE1hcmdpbj0iMCwwLDEwLDAiLz4KICAgICAgICAgICAgICAgICAgICAgICAgPEJ1dHRvbiB4Ok5hbWU9ImJ0bkJyb3dzZSIgR3JpZC5Db2x1bW49IjEiIENvbnRlbnQ9IkNo4buNbiBUaMawIE3hu6VjLi4uIiBTdHlsZT0ie1N0YXRpY1Jlc291cmNlIFNlY29uZGFyeUJ0bn0iIEhlaWdodD0iMzIiLz4KICAgICAgICAgICAgICAgICAgICA8L0dyaWQ+CiAgICAgICAgICAgICAgICA8L1N0YWNrUGFuZWw+CiAgICAgICAgICAgIDwvQm9yZGVyPgoKICAgICAgICAgICAgPCEtLSBDQVJEIDI6IENPTkZJRyAtLT4KICAgICAgICAgICAgPEJvcmRlciBHcmlkLlJvdz0iMSIgQmFja2dyb3VuZD0iV2hpdGUiIEJvcmRlckJydXNoPSIjRTJFOEYwIiBCb3JkZXJUaGlja25lc3M9IjEiIENvcm5lclJhZGl1cz0iOCIgUGFkZGluZz0iMTQsMTAiIE1hcmdpbj0iMCwwLDAsMTAiPgogICAgICAgICAgICAgICAgPFN0YWNrUGFuZWw+CiAgICAgICAgICAgICAgICAgICAgPFRleHRCbG9jayBUZXh0PSLimpnvuI8gIEPhuqV1IEjDrG5oIEzhu41jICZhbXA7IFRow7RuZyBUaW4gWHXhuqV0IELDoW8gQ8OhbyIgRm9udFdlaWdodD0iQm9sZCIgRm9yZWdyb3VuZD0iIzBGMTcyQSIgRm9udFNpemU9IjEyIiBNYXJnaW49IjAsMCwwLDgiLz4KICAgICAgICAgICAgICAgICAgICAKICAgICAgICAgICAgICAgICAgICA8R3JpZCBNYXJnaW49IjAsMCwwLDYiPgogICAgICAgICAgICAgICAgICAgICAgICA8R3JpZC5Db2x1bW5EZWZpbml0aW9ucz4KICAgICAgICAgICAgICAgICAgICAgICAgICAgIDxDb2x1bW5EZWZpbml0aW9uIFdpZHRoPSJBdXRvIi8+CiAgICAgICAgICAgICAgICAgICAgICAgICAgICA8Q29sdW1uRGVmaW5pdGlvbiBXaWR0aD0iMTYwIi8+CiAgICAgICAgICAgICAgICAgICAgICAgICAgICA8Q29sdW1uRGVmaW5pdGlvbiBXaWR0aD0iQXV0byIvPgogICAgICAgICAgICAgICAgICAgICAgICAgICAgPENvbHVtbkRlZmluaXRpb24gV2lkdGg9IioiLz4KICAgICAgICAgICAgICAgICAgICAgICAgPC9HcmlkLkNvbHVtbkRlZmluaXRpb25zPgogICAgICAgICAgICAgICAgICAgICAgICA8VGV4dEJsb2NrIEdyaWQuQ29sdW1uPSIwIiBUZXh0PSJMb+G6oWkgdHLhu6sgVMOhYyBnaeG6ozogIiBWZXJ0aWNhbEFsaWdubWVudD0iQ2VudGVyIiBGb3JlZ3JvdW5kPSIjNDc1NTY5IiBGb250U2l6ZT0iMTEiIE1hcmdpbj0iMCwwLDgsMCIvPgogICAgICAgICAgICAgICAgICAgICAgICA8VGV4dEJveCB4Ok5hbWU9InR4dEV4Y2x1ZGUiIEdyaWQuQ29sdW1uPSIxIiBIZWlnaHQ9IjI4IiBWZXJ0aWNhbENvbnRlbnRBbGlnbm1lbnQ9IkNlbnRlciIgUGFkZGluZz0iNiwwIiBGb250U2l6ZT0iMTEiIFRleHQ9IkhBSSIvPgoKICAgICAgICAgICAgICAgICAgICAgICAgPFRleHRCbG9jayBHcmlkLkNvbHVtbj0iMiIgVGV4dD0iVMOqbiBmaWxlIEV4Y2VsIGvhur90IHh14bqldDogIiBWZXJ0aWNhbEFsaWdubWVudD0iQ2VudGVyIiBGb3JlZ3JvdW5kPSIjNDc1NTY5IiBGb250U2l6ZT0iMTEiIE1hcmdpbj0iMjAsMCw4LDAiLz4KICAgICAgICAgICAgICAgICAgICAgICAgPFRleHRCb3ggeDpOYW1lPSJ0eHRPdXRwdXROYW1lIiBHcmlkLkNvbHVtbj0iMyIgSGVpZ2h0PSIyOCIgVmVydGljYWxDb250ZW50QWxpZ25tZW50PSJDZW50ZXIiIFBhZGRpbmc9IjYsMCIgRm9udFNpemU9IjExIiBUZXh0PSJUb25nX0hvcF9NYXJrdXBfR0ZfUmV2aWV3XzEwLjExLjI2Lnhsc3giLz4KICAgICAgICAgICAgICAgICAgICA8L0dyaWQ+CgogICAgICAgICAgICAgICAgICAgIDxHcmlkIE1hcmdpbj0iMCw0LDAsNiI+CiAgICAgICAgICAgICAgICAgICAgICAgIDxHcmlkLkNvbHVtbkRlZmluaXRpb25zPgogICAgICAgICAgICAgICAgICAgICAgICAgICAgPENvbHVtbkRlZmluaXRpb24gV2lkdGg9IkF1dG8iLz4KICAgICAgICAgICAgICAgICAgICAgICAgICAgIDxDb2x1bW5EZWZpbml0aW9uIFdpZHRoPSIqIi8+CiAgICAgICAgICAgICAgICAgICAgICAgIDwvR3JpZC5Db2x1bW5EZWZpbml0aW9ucz4KICAgICAgICAgICAgICAgICAgICAgICAgPFRleHRCbG9jayBHcmlkLkNvbHVtbj0iMCIgVGV4dD0iVMOqbiBE4buxIMOBbjogIiBWZXJ0aWNhbEFsaWdubWVudD0iQ2VudGVyIiBGb3JlZ3JvdW5kPSIjNDc1NTY5IiBGb250U2l6ZT0iMTEiIE1hcmdpbj0iMCwwLDgsMCIvPgogICAgICAgICAgICAgICAgICAgICAgICA8VGV4dEJveCB4Ok5hbWU9InR4dFByb2plY3QiIEdyaWQuQ29sdW1uPSIxIiBIZWlnaHQ9IjI4IiBWZXJ0aWNhbENvbnRlbnRBbGlnbm1lbnQ9IkNlbnRlciIgUGFkZGluZz0iNiwwIiBGb250U2l6ZT0iMTEiIFRleHQ9IlNvbGFjZSBBcGFydG1lbnQgKEh1bnRlciBQcmVjYXN0IC8gR1dIKSIvPgogICAgICAgICAgICAgICAgICAgIDwvR3JpZD4KCiAgICAgICAgICAgICAgICAgICAgPFN0YWNrUGFuZWwgT3JpZW50YXRpb249Ikhvcml6b250YWwiIE1hcmdpbj0iMCw0LDAsMCI+CiAgICAgICAgICAgICAgICAgICAgICAgIDxUZXh0QmxvY2sgVGV4dD0ixJDhu4tuaCBk4bqhbmcgcXXDqXQ6ICIgVmVydGljYWxBbGlnbm1lbnQ9IkNlbnRlciIgRm9yZWdyb3VuZD0iIzQ3NTU2OSIgRm9udFNpemU9IjExIiBNYXJnaW49IjAsMCwxMiwwIi8+CiAgICAgICAgICAgICAgICAgICAgICAgIDxDaGVja0JveCB4Ok5hbWU9ImNoa1BkZiIgQ29udGVudD0iUERGIE1hcmt1cHMgKEJsdWViZWFtKSIgSXNDaGVja2VkPSJUcnVlIiBWZXJ0aWNhbEFsaWdubWVudD0iQ2VudGVyIiBNYXJnaW49IjAsMCwxNCwwIi8+CiAgICAgICAgICAgICAgICAgICAgICAgIDxDaGVja0JveCB4Ok5hbWU9ImNoa01zZyIgQ29udGVudD0iRW1haWwgT3V0bG9vayAoLm1zZyAvIC5lbWwpIiBJc0NoZWNrZWQ9IlRydWUiIFZlcnRpY2FsQWxpZ25tZW50PSJDZW50ZXIiIE1hcmdpbj0iMCwwLDE0LDAiLz4KICAgICAgICAgICAgICAgICAgICAgICAgPENoZWNrQm94IHg6TmFtZT0iY2hrVHh0IiBDb250ZW50PSJUZXh0IE5vdGVzICgudHh0IC8gLm1kKSIgSXNDaGVja2VkPSJUcnVlIiBWZXJ0aWNhbEFsaWdubWVudD0iQ2VudGVyIi8+CiAgICAgICAgICAgICAgICAgICAgPC9TdGFja1BhbmVsPgogICAgICAgICAgICAgICAgPC9TdGFja1BhbmVsPgogICAgICAgICAgICA8L0JvcmRlcj4KCiAgICAgICAgICAgIDwhLS0gQ0FSRCAzOiBMT0cgJiBQUk9HUkVTUyAtLT4KICAgICAgICAgICAgPEJvcmRlciBHcmlkLlJvdz0iMiIgQmFja2dyb3VuZD0iV2hpdGUiIEJvcmRlckJydXNoPSIjRTJFOEYwIiBCb3JkZXJUaGlja25lc3M9IjEiIENvcm5lclJhZGl1cz0iOCIgUGFkZGluZz0iMTQsMTAiIE1hcmdpbj0iMCwwLDAsMTIiPgogICAgICAgICAgICAgICAgPEdyaWQ+CiAgICAgICAgICAgICAgICAgICAgPEdyaWQuUm93RGVmaW5pdGlvbnM+CiAgICAgICAgICAgICAgICAgICAgICAgIDxSb3dEZWZpbml0aW9uIEhlaWdodD0iQXV0byIvPgogICAgICAgICAgICAgICAgICAgICAgICA8Um93RGVmaW5pdGlvbiBIZWlnaHQ9IkF1dG8iLz4KICAgICAgICAgICAgICAgICAgICAgICAgPFJvd0RlZmluaXRpb24gSGVpZ2h0PSIqIi8+CiAgICAgICAgICAgICAgICAgICAgPC9HcmlkLlJvd0RlZmluaXRpb25zPgogICAgICAgICAgICAgICAgICAgIAogICAgICAgICAgICAgICAgICAgIDxUZXh0QmxvY2sgR3JpZC5Sb3c9IjAiIFRleHQ9IvCfk4ogIFRp4bq/biBUcsOsbmggJmFtcDsgTmjhuq10IEvDvSBUaOG7nWkgR2lhbiBUaOG7sWMiIEZvbnRXZWlnaHQ9IkJvbGQiIEZvcmVncm91bmQ9IiMwRjE3MkEiIEZvbnRTaXplPSIxMiIgTWFyZ2luPSIwLDAsMCw2Ii8+CiAgICAgICAgICAgICAgICAgICAgCiAgICAgICAgICAgICAgICAgICAgPFByb2dyZXNzQmFyIHg6TmFtZT0icHJvZ3Jlc3NCYXIiIEdyaWQuUm93PSIxIiBIZWlnaHQ9IjgiIE1hcmdpbj0iMCwwLDAsOCIgVmFsdWU9IjAiIE1heGltdW09IjEwMCIgQmFja2dyb3VuZD0iI0UyRThGMCIgRm9yZWdyb3VuZD0iIzI1NjNFQiIvPgogICAgICAgICAgICAgICAgICAgIAogICAgICAgICAgICAgICAgICAgIDxUZXh0Qm94IHg6TmFtZT0idHh0TG9nIiBHcmlkLlJvdz0iMiIgQmFja2dyb3VuZD0iIzBGMTcyQSIgRm9yZWdyb3VuZD0iI0UyRThGMCIgRm9udEZhbWlseT0iQ29uc29sYXMiIEZvbnRTaXplPSIxMSIgCiAgICAgICAgICAgICAgICAgICAgICAgICAgICAgSXNSZWFkT25seT0iVHJ1ZSIgVmVydGljYWxTY3JvbGxCYXJWaXNpYmlsaXR5PSJBdXRvIiBIb3Jpem9udGFsU2Nyb2xsQmFyVmlzaWJpbGl0eT0iQXV0byIKICAgICAgICAgICAgICAgICAgICAgICAgICAgICBQYWRkaW5nPSIxMCIgQm9yZGVyVGhpY2tuZXNzPSIwIiBUZXh0V3JhcHBpbmc9IldyYXAiLz4KICAgICAgICAgICAgICAgIDwvR3JpZD4KICAgICAgICAgICAgPC9Cb3JkZXI+CgogICAgICAgICAgICA8IS0tIEJVVFRPTiBBQ1RJT05TIC0tPgogICAgICAgICAgICA8R3JpZCBHcmlkLlJvdz0iMyI+CiAgICAgICAgICAgICAgICA8R3JpZC5Db2x1bW5EZWZpbml0aW9ucz4KICAgICAgICAgICAgICAgICAgICA8Q29sdW1uRGVmaW5pdGlvbiBXaWR0aD0iKiIvPgogICAgICAgICAgICAgICAgICAgIDxDb2x1bW5EZWZpbml0aW9uIFdpZHRoPSJBdXRvIi8+CiAgICAgICAgICAgICAgICA8L0dyaWQuQ29sdW1uRGVmaW5pdGlvbnM+CiAgICAgICAgICAgICAgICA8QnV0dG9uIHg6TmFtZT0iYnRuUnVuIiBHcmlkLkNvbHVtbj0iMCIgQ29udGVudD0i8J+agCAgQuG6rlQgxJDhuqZVIFThu5RORyBI4buiUCBFWENFTCIgU3R5bGU9IntTdGF0aWNSZXNvdXJjZSBQcmltYXJ5QnRufSIgSGVpZ2h0PSI0MiIgSG9yaXpvbnRhbEFsaWdubWVudD0iTGVmdCIgV2lkdGg9IjI0MCIvPgoKICAgICAgICAgICAgICAgIDxTdGFja1BhbmVsIEdyaWQuQ29sdW1uPSIxIiBPcmllbnRhdGlvbj0iSG9yaXpvbnRhbCI+CiAgICAgICAgICAgICAgICAgICAgPEJ1dHRvbiB4Ok5hbWU9ImJ0bk9wZW5GaWxlIiBDb250ZW50PSLwn5OCIE3hu58gRmlsZSBFeGNlbCIgU3R5bGU9IntTdGF0aWNSZXNvdXJjZSBUZWFsQnRufSIgSGVpZ2h0PSI0MiIgTWFyZ2luPSIwLDAsMTAsMCIgSXNFbmFibGVkPSJGYWxzZSIvPgogICAgICAgICAgICAgICAgICAgIDxCdXR0b24geDpOYW1lPSJidG5PcGVuRm9sZGVyIiBDb250ZW50PSLwn5OBIE3hu58gVGjGsCBN4bulYyIgU3R5bGU9IntTdGF0aWNSZXNvdXJjZSBTZWNvbmRhcnlCdG59IiBIZWlnaHQ9IjQyIiBJc0VuYWJsZWQ9IkZhbHNlIi8+CiAgICAgICAgICAgICAgICA8L1N0YWNrUGFuZWw+CiAgICAgICAgICAgIDwvR3JpZD4KICAgICAgICA8L0dyaWQ+CiAgICA8L0dyaWQ+CjwvV2luZG93Pg==";

        [STAThread]
        public static void Main() {
            try {
                var app = new Program();
                app.InitializeComponent();
                app.Run();
            } catch (Exception ex) {
                try {
                    File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "crash.log"), ex.ToString());
                } catch {}
                MessageBox.Show(ex.ToString(), "WPF Crash Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void InitializeComponent() {
            byte[] xamlBytes = Convert.FromBase64String(EMBEDDED_XAML_B64);
            using (var ms = new MemoryStream(xamlBytes)) {
                _mainWindow = (Window)XamlReader.Load(ms);
            }

            _txtFolder = (TextBox)_mainWindow.FindName("txtFolder");
            _txtExclude = (TextBox)_mainWindow.FindName("txtExclude");
            _txtProject = (TextBox)_mainWindow.FindName("txtProject");
            _txtOutputName = (TextBox)_mainWindow.FindName("txtOutputName");
            _chkPdf = (CheckBox)_mainWindow.FindName("chkPdf");
            _chkMsg = (CheckBox)_mainWindow.FindName("chkMsg");
            _chkTxt = (CheckBox)_mainWindow.FindName("chkTxt");
            _progressBar = (ProgressBar)_mainWindow.FindName("progressBar");
            _txtLog = (TextBox)_mainWindow.FindName("txtLog");
            _btnRun = (Button)_mainWindow.FindName("btnRun");
            _btnOpenFile = (Button)_mainWindow.FindName("btnOpenFile");
            _btnOpenFolder = (Button)_mainWindow.FindName("btnOpenFolder");
            var btnBrowse = (Button)_mainWindow.FindName("btnBrowse");

            string defaultFolder = @"C:\Users\HAI\HPCE Pty Ltd\Projects - Documents\HPCE\261125_GWH - Hunter Precast\ACAD\Incoming\Hunter Precast\Solace\3.Shop Drawing\Ground Floor\10.11.26 Review GF reIFA\Combine";
            if (Directory.Exists(defaultFolder)) {
                _txtFolder.Text = defaultFolder;
            } else {
                _txtFolder.Text = AppDomain.CurrentDomain.BaseDirectory;
            }

            btnBrowse.Click += (s, e) => OnBrowseFolder();
            _btnRun.Click += (s, e) => OnStartConsolidation();
            _btnOpenFile.Click += (s, e) => OnOpenFile();
            _btnOpenFolder.Click += (s, e) => OnOpenFolder();

            AppendLog("Hệ thống sẵn sàng! Vui lòng chọn thư mục chứa hồ sơ review và bấm 'BẮT ĐẦU TỔNG HỢP EXCEL'.");
            _mainWindow.Show();
        }

        private void AppendLog(string message) {
            _mainWindow.Dispatcher.Invoke(new Action(() => {
                _txtLog.AppendText(message + "\r\n");
                _txtLog.ScrollToEnd();
            }));
        }

        private void SetProgress(double val) {
            _mainWindow.Dispatcher.Invoke(new Action(() => {
                _progressBar.Value = val;
            }));
        }

        private void OnBrowseFolder() {
            var dlg = new FolderBrowserDialog();
            dlg.Description = "Chọn thư mục chứa hồ sơ review (PDF, MSG, EML...)";
            dlg.ShowNewFolderButton = false;
            if (Directory.Exists(_txtFolder.Text)) {
                dlg.SelectedPath = _txtFolder.Text;
            }
            if (dlg.ShowDialog() == DialogResult.OK) {
                _txtFolder.Text = dlg.SelectedPath;
                AppendLog("Đã chọn thư mục: " + dlg.SelectedPath);
            }
        }

        private void OnStartConsolidation() {
            string folder = _txtFolder.Text.Trim();
            if (!Directory.Exists(folder)) {
                MessageBox.Show("Vui lòng chọn thư mục review hợp lệ!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string exclude = _txtExclude.Text.Trim();
            string projName = _txtProject.Text.Trim();
            string outName = _txtOutputName.Text.Trim();
            if (!outName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) {
                outName += ".xlsx";
            }

            _lastFolder = folder;
            _lastGeneratedFile = Path.Combine(folder, outName);

            _btnRun.IsEnabled = false;
            _btnOpenFile.IsEnabled = false;
            _btnOpenFolder.IsEnabled = false;
            SetProgress(10);

            AppendLog("\r\n============================================================");
            AppendLog("Khởi động tiến trình tổng hợp review markups...");
            AppendLog("Thư mục: " + folder);
            AppendLog("Tác giả loại trừ: " + exclude);

            ThreadPool.QueueUserWorkItem((state) => {
                ExecutePythonConsolidator(folder, exclude, outName, projName);
            });
        }

        private void ExecutePythonConsolidator(string folder, string exclude, string outName, string projName) {
            try {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string scriptPath = Path.Combine(baseDir, "main.py");
                if (!File.Exists(scriptPath)) {
                    scriptPath = @"d:\PhânTích& Update\HPCE_Markup_Consolidator\main.py";
                }

                if (!File.Exists(scriptPath)) {
                    AppendLog("❌ Lỗi: Không tìm thấy file script main.py tại: " + scriptPath);
                    _mainWindow.Dispatcher.Invoke(new Action(() => { _btnRun.IsEnabled = true; }));
                    return;
                }

                SetProgress(30);

                var psi = new ProcessStartInfo();
                psi.FileName = "py.exe";
                psi.Arguments = string.Format("\"{0}\" --cli -f \"{1}\" -e \"{2}\" -o \"{3}\" -p \"{4}\"", 
                    scriptPath, folder, exclude, outName, projName);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;

                Process proc = null;
                try {
                    proc = Process.Start(psi);
                } catch {
                    psi.FileName = "python.exe";
                    proc = Process.Start(psi);
                }

                if (proc == null) {
                    AppendLog("❌ Lỗi: Không thể khởi chạy tiến trình Python.");
                    _mainWindow.Dispatcher.Invoke(new Action(() => { _btnRun.IsEnabled = true; }));
                    return;
                }

                SetProgress(50);

                while (!proc.StandardOutput.EndOfStream) {
                    string line = proc.StandardOutput.ReadLine();
                    if (!string.IsNullOrEmpty(line)) {
                        AppendLog(line);
                        if (line.Contains("Tìm thấy:")) SetProgress(65);
                        if (line.Contains("Đang gom nhóm")) SetProgress(80);
                        if (line.Contains("Đang xuất file")) SetProgress(90);
                    }
                }

                string err = proc.StandardError.ReadToEnd();
                proc.WaitForExit();

                if (!string.IsNullOrEmpty(err)) {
                    AppendLog("Ghi chú tiến trình: " + err);
                }

                if (proc.ExitCode == 0 && File.Exists(_lastGeneratedFile)) {
                    SetProgress(100);
                    AppendLog("✅ HOÀN TẤT THÀNH CÔNG! File đã được tạo hoàn chỉnh.");
                    AppendLog("Đường dẫn file: " + _lastGeneratedFile);
                    AppendLog("============================================================");

                    _mainWindow.Dispatcher.Invoke(new Action(() => {
                        _btnRun.IsEnabled = true;
                        _btnOpenFile.IsEnabled = true;
                        _btnOpenFolder.IsEnabled = true;

                        var res = MessageBox.Show(
                            "Đã xuất thành công file Excel tổng hợp:\n\n" + Path.GetFileName(_lastGeneratedFile) + 
                            "\n\nBạn có muốn mở file Excel ngay bây giờ không?",
                            "Xuất Thành Công - HPCE",
                            MessageBoxButton.YesNo,
                            MessageBoxImage.Information);

                        if (res == MessageBoxResult.Yes) {
                            OnOpenFile();
                        }
                    }));
                } else {
                    AppendLog("❌ Quá trình kết xuất thất bại hoặc mã lỗi: " + proc.ExitCode);
                    _mainWindow.Dispatcher.Invoke(new Action(() => { _btnRun.IsEnabled = true; }));
                }

            } catch (Exception ex) {
                AppendLog("❌ Ngoại lệ hệ thống: " + ex.Message);
                _mainWindow.Dispatcher.Invoke(new Action(() => { _btnRun.IsEnabled = true; }));
            }
        }

        private void OnOpenFile() {
            if (!string.IsNullOrEmpty(_lastGeneratedFile) && File.Exists(_lastGeneratedFile)) {
                try {
                    Process.Start(_lastGeneratedFile);
                } catch (Exception ex) {
                    MessageBox.Show("Không thể mở file: " + ex.Message, "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void OnOpenFolder() {
            if (!string.IsNullOrEmpty(_lastFolder) && Directory.Exists(_lastFolder)) {
                try {
                    Process.Start("explorer.exe", "\"" + _lastFolder + "\"");
                } catch (Exception ex) {
                    MessageBox.Show("Không thể mở thư mục: " + ex.Message, "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }
    }
}
