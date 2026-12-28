using System;

namespace MyCodex.Infrastructure.AuthenticationCenter
{
    // Normal requests also require an entry in AuthenticationHostRelease.CompatibleReleases.
    internal static class AuthenticationHostUpgradeSources
    {
        internal const string V061Source = "dc416aebb3b4d2dd062aff7c7361f9388b88e9d7";
        internal const string V061LinuxX64 = "79f79a54d7de1dd564be4fc26c9b4be84b95a8c2b4546062db9c585dac4860a8";
        internal const string V061LinuxArm64 = "8e1aa3a9ac076fc29d177018e02cf92c810e878a094d7d39c2e74792dc0a4a69";
        internal const string V061MacArm64 = "a8cd5fd5b48490ac1a27b11fe674dc8a1f428f44d7077280159f918288e59bff";

        internal static bool Contains(string version, string revision, string target, string sha256)
        {
            bool Matches(string source, string linuxX64, string linuxArm64, string macArm64)
            {
                var digest = target == "x86_64-unknown-linux-gnu" ? linuxX64 :
                    target == "aarch64-unknown-linux-gnu" ? linuxArm64 :
                    target == "aarch64-apple-darwin" ? macArm64 : null;
                return source == revision && digest != null && string.Equals(digest, sha256, StringComparison.OrdinalIgnoreCase);
            }

            switch (version)
            {
                case "0.6.1": return Matches(V061Source, V061LinuxX64, V061LinuxArm64, V061MacArm64);
                case "0.6.0": return Matches("b556726e76ba99932a1d1b2ae91b7f9a7b324610",
                    "d75bd6c7e0a0c65ef889469d775d34686ec6f2be84e0ecc4b6c8951371a99006",
                    "a56aed6290d77573beeecf6200fa0af903c9e9bdc408e9a1900a8824abf455ce",
                    "4be4f3885bb5b02d57932a47366edc0bb3569b2cfca6ab43af66195549babfb8");
                case "0.5.6": return Matches("179cb05ab63e6c8b49f258a95626a9243d34a11d",
                    "04632fc064a1b50e5820d23aa63b5fc5be1ddf4814357172d114341d5737d95c",
                    "26fcdab19cd53e6a782679933d90ceae6e7e55dc346157611794e01ef10bc1e6",
                    "50c31d4ec2c6e4011192dcfa4ff58c15b22cf96488194259810b22e84dc85512");
                case "0.5.5": return Matches("07bfb43ab61b64d54f36baeedb8ad05914af2ade",
                    "1a432249262460ed3abc766a199087678a7d057c58ff392bd5f15ff9578e2ab2",
                    "239c9f5d486d5d3cc97932c183f631836a2db37768f95253dce46bbe882f9b0b",
                    "18ba219013b2198d90de5a2fc9730eec585dafc740df5e3412d0b934f068c6d9");
                case "0.5.4": return Matches("287607317b7492770d7dce0c03489901bfe47d0c",
                    "34d3204b089a3a14720133b2e9b620ceff9128dd1f8318ca041924251dca701a",
                    "658e160a9a87293b867599651e30de14f1c5a9022c8c9544af060ed69bd31786",
                    "31627f73ccb132f946987ec48450fc6c3e779a8dd97686e7a20ac76380259852");
                case "0.5.3": return Matches("1733e1ab44db7d68d6155efec1513c4b28e107d0",
                    "7674159becfde9538d5e95579e80d0f4a987cd409d425dbb996729233759b871",
                    "ee0e4144ebbdf0f9addd40e29c4bfe85a88a4164b8f2731569e42f5685442b71",
                    "b6bb485a145c8a57f1f72cb5f9089e3feb6b7acc7a2b176ae1f92c3b89e21c58");
                case "0.5.2": return Matches("277e283d5845d263a8d0767083020695073efccf",
                    "1544218a1d2760d3862f01bc467011529fe07ada0b9714204a1ccf861dc22673",
                    "6947681a79f8d740947373455102ac08bd9f4083d907538620d88c239d64bb7e",
                    "f0d0eb5e2956ce996a0a8e1b9c385476a67639d7e4c0bd603640775de638acb3");
                case "0.5.1": return Matches("341fe383bd4501493213fd56d5edfd237dfc8a4e",
                    "365d3a9038f0286bf79d4d7e8a9ba6848c0c99a5643ab2d5a9a89ed55ee8ffdc",
                    "f437625e359338cfc7d0be0d8d1f1eb91ce8be3d08a2d865a50d396791bfb79f",
                    "025d7c0f43a7da7f8438e56fba54e1278cd1b2e1a8ffdbcb3df8c922de00be38");
                case "0.5.0": return Matches("aeef9eae917bde217aba924bb592024a34299cd8",
                    "41268c119be7f83bab963d1cb29f6f54b512e11c3ec6baa7f67ec643f5d09fde",
                    "cb649541cfd99f87cca323f3560b84b71de721d2c2439a38844f8f20c0a9419b",
                    "c40cfc811c1223ec6d4109f7c2c70081872c182eb0c057b713b55264c10d2f7b");
                case "0.4.2": return Matches("e120f4dd61c339763bb33b53105c9e182d679ea4",
                    "817944f0f5e8bc253095b3de1a83afa3eae1b92e7051a1e673f102be5ab2c2e2",
                    "cafc29934635b196031a3314eb421e68f3b85b45e60532ecf18adfd403454956",
                    "5a39f2aeff14694d706b2f895079d588990d70d3cdafe591d6251ca9389d2be4");
                case "0.4.1": return Matches("cb24120fe6d9d03e2f3998fab8a2b292e231fc8b",
                    "cc8da32032922a58b1755459ab1047e36b91ec1f49abc4e358bfbe00d16faa71",
                    "e2ecaf0212fa6933ea40213faea60e4cc86ec2542e6fc65437e602604a54df49",
                    "393a16ccb2b9b1593432339938814add601ecd8bb4ba2bdc2f8e119318a8de0b");
                case "0.4.0": return Matches("3578e9083a058ab9c9a3cfb0b6be5e4d3201fc7f",
                    "76faac1de93a56575422ea13476084485cfd15e186574d6f4204a7cccf2921c6",
                    "fa8d9520cce84c29cffc6df486efc07c14710ec82922175f3cd0cc3731f8d804",
                    "66159b5a8a8f3b448c7de5bc34c73ae8533bba923260cd3f1d57212dac247201");
                case "0.3.12": return Matches("425c6301abfbf0e67cbdacd04d8c914a7b77ac67",
                    "ec3dfe275eb10543869e5ca0af5f5f33cf16f7865bd5e44df679e1fc55c20df2",
                    "d341854852693b63e083ffad540161ac27f731d0d40f4993a986a77971e9f1b3",
                    "90481a66e1c9a4aa9076de67ec1ca8b546c78777d9786871f489c98312b4dd24");
                case "0.3.11": return Matches("db8aaeb16afd633e6fc2a880a7832ef8c376154f",
                    "4ff895f1c51be81ab5f3f39e992240a714697f080c4471364a07cf1230f27bf6",
                    "c21dc5dc083a638a3b0056a919c7dabe1ddc5bd0af93d27a7fcbdd139b1e1c5d",
                    "968bef2266c7cd67c60c3329ae81351ba38514d2937c55ff0d376a4e3ca9f5be");
                case "0.3.10": return Matches("18ccacaa411f43d6d98c3a76ef0dd822d3d51e1e",
                    "a6b52dfb15104d2e5b146fea6e0a4b885f4e9e32e336ae69ed9bc961b662073e",
                    "2edf334f308ae2df465034714fa17fb1bdf4549f91d0c2ec28b6d5e916a75450",
                    "4817ca25385b0f140e63711045eaef4993dd5671d24919df480b0b2f8cb74028");
                case "0.3.9": return Matches("4c282d44b109ee69ef121ade87ba82e1273fd3e5",
                    "b200fe18b59dc6695be9bb82e8ed3df71457ec1e57faa310b3c93f73a2b8f997",
                    "beba86b6e8689969a506834bef93b57a7008fdff27d3bcc4b847374500704801",
                    "6c91c662636908c4d7a3f556f040ec999e0886f6699c4a7688c7829d2f766773");
                case "0.3.8": return Matches("bf6eb7cf0468d83a5da1094eea08e8b39f7dbeac",
                    "775d6e4470dd0efc0ec61e3fc9ef7a4ca659f3c14a0018864f51b5f7b3ef25f6",
                    "1562a20aeafb0ac9ca6c86f4a2c3502602f3a29518178aec76b9fdd170d8a856",
                    "8472370dcd9121f122929a44c35d83786d3cacb9739c3760266c1c5776ad2b6b");
                case "0.3.7": return Matches("0f332c8c029ad5bf5045ac3c44c6283e492a7a7c",
                    "4b85cc645858fc6f8336d26c9df56ecffa49e07013ba96a6ec2cf29f6144cebc",
                    "6ed39a09b9d8489050852e5ff1c9a0d85a60c7b3128d3db365e61e400c6df388",
                    "cfcee2e07c7a0183e6cb7b190800e2e61b9dbcf8a6c197a1b12bccb2c44a8f08");
                default: return false;
            }
        }
    }
}
