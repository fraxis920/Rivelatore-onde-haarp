namespace DataHandler
{
    class Lexer
    {
        
        struct LexerCursor      
        {
            public int Position;
            public int Line;
            public int Column;
        }
        LexerCursor Cursor = new LexerCursor
        {
            Position = 0,
            Line = 1,
            Column = 1
        };
       private string data = "";
       public void Set(string data)
        {
            this.data = data;
        }
       public void ResetVariable()
        {
            Cursor.Position = 0;
            Cursor.Line = 1;
            Cursor.Column = 1;
            word = "";
            data = "";
        }
       public void ResetList()
        {
            TokenList.Clear();
        }
       private string word = "";
       public List<Token> TokenList {get; private set;} = new();
       private void Advance() => Cursor.Position++; 
       private char CurrentChar() => data[Cursor.Position];
       private void StoreChar() => word += data[Cursor.Position];
       private char PeekChar(int offset) => data[Cursor.Position + offset];
       private void ResetString() => word = "";
       private bool IsOutOfRange() => Cursor.Position+1 >= data.Length;
       // '-' davanti a una cifra e' il segno di un numero negativo (es. "Potenza: -45.20"),
       // in tutti gli altri casi resta un carattere da scartare.
       private bool IsMinusSign()
       {
            return CurrentChar() == '-'
                   && Cursor.Position + 1 < data.Length
                   && char.IsDigit(PeekChar(1));
       }

       private bool IsUnwanted()
       {
            return (CurrentChar() == '-' && !IsMinusSign())
                   || CurrentChar() == '|'
                   || CurrentChar() == '='
                   || CurrentChar() == '_'
                   || CurrentChar() == '%'
                   || CurrentChar() == '['
                   || CurrentChar() == ']'
                   || (CurrentChar() == 'V' && char.IsWhiteSpace(PeekChar(1)));
       }

        public void StartLexing()
        {
            
            while (!IsOutOfRange())
            {
                SkipUnwantedChar();
                if(!IsOutOfRange()) 
                {
                    StoreChar();
                    CeckWord();
                }
                if(!IsOutOfRange())
                    Advance();
            }
        }

        private void SkipUnwantedChar()
        {
            if(char.IsWhiteSpace(CurrentChar()) || IsUnwanted())
                do
                {
                    Advance();
                } while(!IsOutOfRange() && (char.IsWhiteSpace(CurrentChar()) || IsUnwanted()));
        }

        private void CeckWord()
        {
            if(word == ":") 
                StoreToken(TokenType.Colon);

            else if(word == ".") 
                StoreToken(TokenType.Dot);

            else if(char.IsNumber(CurrentChar())) 
                StoreIntValue();

            // l'identificatore finisce anche quando una lettera e' seguita da una cifra:
            // "Battery85" -> Identifier "Battery" + IntValue "85"
            else if(PeekChar(1) == ':' || PeekChar(1) == '.' || char.IsWhiteSpace(PeekChar(1))
                    || (char.IsLetter(CurrentChar()) && char.IsDigit(PeekChar(1)))) 
                StoreToken(TokenType.Identifier);         
        }

        private void StoreIntValue()
        {
            bool Isfloat = false;
            while(!IsOutOfRange() && (char.IsNumber(PeekChar(1)) || PeekChar(1) == '.'))
            {
                Advance();
                StoreChar();
                if(CurrentChar() == '.') Isfloat = true;  
            }
            if(Isfloat) 
                StoreToken(TokenType.FloatValue);
            else 
                StoreToken(TokenType.IntValue);
        }

        private void StoreToken(TokenType type)
        {
            TokenList.Add(new Token {Type = type, Value = word});
            DebugLogger.Debug("Lexer", $"New Token: {type}, {word}");
            ResetString();
        }
    }
}
